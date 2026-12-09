const { test } = require('node:test');
const assert = require('node:assert/strict');
const http = require('node:http');
const { spawnSync } = require('node:child_process');
const fs = require('node:fs/promises');
const path = require('node:path');
const { createServer, environmentConfig } = require('./server.cjs');

async function listen(server) {
  await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
  return `http://127.0.0.1:${server.address().port}`;
}
async function close(server) {
  server.closeAllConnections();
  await new Promise((resolve, reject) => server.close(error => error ? reject(error) : resolve()));
}
test('static hosting, public runtime configuration, and authenticated proxy use one origin', async t => {
  const directory = await fs.mkdtemp(path.join(__dirname, '.server-test-'));
  const root = path.join(directory, 'build');
  await fs.mkdir(path.join(root, 'static'), { recursive: true });
  await fs.writeFile(path.join(root, 'index.html'), '<title>Building Operations</title>');
  await fs.writeFile(path.join(root, 'static', 'main.js'), 'console.log("app");');
  await fs.writeFile(path.join(root, 'static', 'main.js.map'), 'source map');
  await fs.writeFile(path.join(directory, 'secret.txt'), 'must not be served');
  const backend = http.createServer((request, response) => {
    response.writeHead(request.url === '/health/ready' ? 200 : 409, { 'Content-Type': 'application/problem+json', 'X-Correlation-ID': 'synthetic-reference',
      'Set-Cookie': '__Host-buildingops.session=synthetic; HttpOnly; Secure; SameSite=Strict; Path=/' });
    response.end(JSON.stringify({ url: request.url, authorization: request.headers.authorization, host: request.headers.host,
      cookie: request.headers.cookie, csrf: request.headers['x-csrf-token'] }));
  });
  const backendUrl = await listen(backend);
  const config = environmentConfig({
    ENTRA_TENANT_ID: '20000000-0000-0000-0000-000000000001',
    ENTRA_WEB_CLIENT_ID: '20000000-0000-0000-0000-000000000002',
    ENTRA_WEB_CLIENT_SECRET: 'not-public-configuration',
    MSSQL_SA_PASSWORD: 'not-public-configuration',
  });
  const server = createServer({ root, backend: backendUrl, config });
  const origin = await listen(server);
  t.after(async () => { await close(server); await close(backend); await fs.rm(directory, { recursive: true }); });
  const page = await fetch(origin);
  assert.match(await page.text(), /Building Operations/);
  assert.equal(page.headers.get('x-content-type-options'), 'nosniff');
  const runtime = await fetch(`${origin}/config.json`);
  assert.equal(runtime.headers.get('cache-control'), 'no-store');
  assert.deepEqual(await runtime.json(), config);
  assert.deepEqual(config, { mode: 'Entra' });
  const asset = await fetch(`${origin}/static/main.js`);
  assert.match(asset.headers.get('cache-control'), /immutable/);
  assert.equal((await fetch(`${origin}/static/main.js.map`)).status, 404);
  assert.equal((await fetch(`${origin}/missing.js`)).status, 404);
  assert.equal((await fetch(`${origin}/..%2fsecret.txt`)).status, 403);
  assert.equal((await fetch(origin, { method: 'POST' })).status, 405);
  const head = await fetch(origin, { method: 'HEAD' });
  assert.equal(await head.text(), '');
  const api = await fetch(`${origin}/api/v1/work-orders?page=2`, { headers: { Cookie: 'synthetic=session' } });
  assert.equal(api.status, 409);
  assert.equal(api.headers.get('x-correlation-id'), 'synthetic-reference');
  assert.equal(api.headers.get('cache-control'), 'no-store');
  assert.deepEqual(await api.json(), { url: '/api/v1/work-orders?page=2', cookie: 'synthetic=session', host: new URL(backendUrl).host });
  const session = await fetch(`${origin}/api/v1/auth/login`, { method: 'POST',
    headers: { Cookie: 'synthetic=session', 'X-CSRF-TOKEN': 'synthetic-csrf' } });
  assert.match(session.headers.get('set-cookie'), /__Host-buildingops.session=synthetic; HttpOnly; Secure; SameSite=Strict/);
  const forwarded = await session.json();
  assert.equal(forwarded.cookie, 'synthetic=session');
  assert.equal(forwarded.csrf, 'synthetic-csrf');
  assert.equal((await fetch(`${origin}/health/ready`)).status, 200);
  const absolute = await new Promise((resolve, reject) => {
    http.get(`${origin}`, { path: 'http://127.0.0.1:9/api/v1/me' }, result => {
      let body = ''; result.on('data', chunk => body += chunk);
      result.on('end', () => resolve(JSON.parse(body)));
    }).on('error', reject);
  });
  assert.equal(absolute.url, '/api/v1/me');
  assert.equal(absolute.host, new URL(backendUrl).host);
});
test('public configuration contains only the supported authentication mode', () => {
  assert.equal(environmentConfig({ AUTH_MODE: 'Local' }).mode, 'Local');
  assert.throws(() => environmentConfig({ AUTH_MODE: 'unknown' }), /AUTH_MODE/);
  assert.deepEqual(environmentConfig({}), { mode: 'Entra' });
  assert.throws(() => createServer({ root: '.', backend: 'file:///local', config: {} }), /HTTP/);
});
test('an unreachable backend returns an explicit 502 rather than the SPA page', async t => {
  const unavailable = http.createServer();
  const url = await listen(unavailable); await close(unavailable);
  const server = createServer({ root: '.', backend: url, config: {} });
  const origin = await listen(server);
  t.after(() => close(server));
  const result = await fetch(`${origin}/api/v1/me`);
  assert.equal(result.status, 502);
  assert.match(await result.text(), /backend is unavailable/);
});
test('the production front door streams Next routes and preserves its nonce policy and cookies', async t => {
  const next = http.createServer((request, response) => {
    response.writeHead(200, {
      'Content-Security-Policy': "script-src 'nonce-synthetic'",
      'Set-Cookie': ['first=one; HttpOnly; Secure', 'second=two; HttpOnly; Secure'],
    });
    response.end(JSON.stringify({ url: request.url, host: request.headers.host,
      forwardedHost: request.headers['x-forwarded-host'], protocol: request.headers['x-forwarded-proto'],
      cookie: request.headers.cookie, csrf: request.headers['x-csrf-token'] }));
  });
  const nextOrigin = await listen(next);
  const server = createServer({ nextOrigin, backend: 'https://backend:8443' });
  const origin = await listen(server);
  t.after(async () => { await close(server); await close(next); });
  const result = await fetch(`${origin}/work-orders?page=2`, {
    headers: { Cookie: 'synthetic=session', 'X-CSRF-TOKEN': 'csrf',
      'X-Forwarded-Proto': 'untrusted', 'X-Forwarded-Host': 'untrusted.test' },
  });
  assert.equal(result.headers.get('content-security-policy'), "script-src 'nonce-synthetic'");
  assert.equal(result.headers.getSetCookie().length, 2);
  assert.deepEqual(await result.json(), { url: '/work-orders?page=2',
    host: new URL(origin).host, forwardedHost: new URL(origin).host, protocol: 'http',
    cookie: 'synthetic=session', csrf: 'csrf' });
});
test('the production listener rejects plaintext without the local Compose override', () => {
  const result = spawnSync(process.execPath, ['server.cjs'], {
    cwd: __dirname,
    env: { ...process.env, NODE_ENV: 'production', TLS_CERT_FILE: '', TLS_KEY_FILE: '', ALLOW_INSECURE_HTTP: '' },
    encoding: 'utf8',
    timeout: 5000,
  });
  assert.notEqual(result.status, 0);
  assert.match(result.stderr, /Plain HTTP is allowed only for the local Compose environment/);
});
