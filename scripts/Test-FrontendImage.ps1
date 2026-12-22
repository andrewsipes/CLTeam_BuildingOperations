[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateNotNullOrEmpty()]
    [string]$Image
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Assert-RancherEngine.ps1') -AllowCiEngine
$inspection = & docker image inspect $Image
if ($LASTEXITCODE -ne 0) { throw "Cannot inspect frontend image: $Image" }
$imageInfo = ($inspection -join "`n" | ConvertFrom-Json)[0]
if (($imageInfo.Config.Entrypoint -join ' ') -ne '/nodejs/bin/node' -or
    ($imageInfo.Config.Cmd -join ' ') -ne 'server.cjs') {
    throw 'The frontend image must retain its Node entrypoint and server command.'
}

$checks = @'
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');

test('runtime uses musl without the vulnerable Debian glibc package', () => {
    assert.equal(process.report.getReport().header.glibcVersionRuntime, undefined);
    assert.match(fs.readFileSync('/lib/apk/db/installed', 'utf8'), /^P:musl$/m);
    assert.equal(fs.existsSync('/var/lib/dpkg/status.d/libc6'), false);
    assert.equal(fs.existsSync('/lib/x86_64-linux-gnu/libc.so.6'), false);
});

test('runtime retains non-root identity, CA certificates and a writable Next cache', () => {
    assert.equal(process.getuid(), 65532);
    assert.equal(process.getgid(), 65532);
    assert.equal(require('node:os').userInfo().username, 'nonroot');
    assert.ok(fs.statSync('/etc/ssl/certs/ca-certificates.crt').size > 0);
    assert.ok(fs.statSync('/usr/local/LICENSE').size > 0);
    assert.equal(fs.statSync('/app/.next/cache').uid, 65532);
    const probe = '/app/.next/cache/.image-contract';
    fs.writeFileSync(probe, 'cache probe', { flag: 'wx' });
    try { assert.equal(fs.readFileSync(probe, 'utf8'), 'cache probe'); }
    finally { fs.unlinkSync(probe); }
});

test('runtime excludes shells, package managers and their command links', () => {
    for (const path of [
        '/bin/sh', '/bin/ash', '/bin/bash', '/bin/busybox', '/sbin/apk',
        '/usr/local/lib/node_modules/npm', '/usr/local/lib/node_modules/corepack',
        '/opt/yarn-v1.22.22', '/usr/local/bin/docker-entrypoint.sh', '/prepare-runtime.cjs',
        ...['npm', 'npx', 'yarn', 'yarnpkg', 'corepack', 'pnpm', 'pnpx']
            .map(name => '/usr/local/bin/' + name)
    ]) {
        assert.throws(() => fs.lstatSync(path), { code: 'ENOENT' }, path);
    }
});

test('standalone Sharp executes native image processing on musl', async () => {
    const sharp = require('sharp');
    const { info } = await sharp({
        create: { width: 1, height: 1, channels: 3, background: '#123456' }
    }).resize(2, 2).png().toBuffer({ resolveWithObject: true });
    assert.equal(info.width, 2);
    assert.equal(info.height, 2);
    assert.equal(info.format, 'png');
});
'@

$checks | & docker run --rm --interactive --network none `
    --cap-drop ALL --security-opt no-new-privileges `
    --entrypoint /nodejs/bin/node $imageInfo.Id -
if ($LASTEXITCODE -ne 0) { throw "Frontend image contract failed: $Image" }
Write-Host "PASS: frontend image contract: $Image ($($imageInfo.Id))"
