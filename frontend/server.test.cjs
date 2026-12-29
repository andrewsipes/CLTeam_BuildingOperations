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
test('liveness carries both serving build IDs through the public frontend', async t => {
  const next = http.createServer((request, response) => {
    response.writeHead(200, { 'X-Backend-Build': '123-2', 'Cache-Control': 'no-store' });
    response.end();
  });
  const nextOrigin = await listen(next);
  const front = createServer({ backend: nextOrigin, nextOrigin, buildId: '123-1' });
  const origin = await listen(front);
  t.after(async () => { await close(front); await close(next); });
  const live = await fetch(`${origin}/health/live`);
  assert.equal(live.headers.get('x-frontend-build'), '123-1');
  assert.equal(live.headers.get('x-backend-build'), '123-2');
  assert.equal(live.headers.get('cache-control'), 'no-store');
  assert.equal((await fetch(`${origin}/sign-in`)).headers.get('x-frontend-build'), null);
});

test('early rejected uploads cannot leave a reused Next socket for following reads or replay writes', async t => {
  const sockets = new Set();
  const requests = [];
  const next = http.createServer((request, response) => {
    sockets.add(request.socket);
    requests.push(`${request.method} ${request.url}`);
    request.resume();
    if (request.url === '/api/v1/upload') {
      response.writeHead(413, { 'Content-Type': 'application/json' });
      response.end('{"status":413}');
      setImmediate(() => request.socket.destroy());
    } else {
      response.writeHead(200, { 'Content-Type': 'application/json' });
      response.end('{"ok":true}');
    }
  });
  const nextOrigin = await listen(next);
  const front = createServer({ backend: nextOrigin, nextOrigin });
  const origin = await listen(front);
  t.after(async () => { await close(front); await close(next); });
  for (let attempt = 0; attempt < 5; attempt++) {
    const rejected = await fetch(`${origin}/api/v1/upload`, { method: 'POST', body: 'x'.repeat(65536) });
    assert.equal(rejected.status, 413);
    await rejected.arrayBuffer();
    assert.deepEqual(await (await fetch(`${origin}/api/v1/read`)).json(), { ok: true });
    assert.deepEqual(await (await fetch(`${origin}/api/v1/issue`, { method: 'POST', body: '{}' })).json(), { ok: true });
  }
  assert.equal(requests.filter(value => value === 'POST /api/v1/issue').length, 5);
  assert.equal(requests.length, 15);
  assert.equal(sockets.size, 15);
});

test('reading upload limits reject known-length and chunked bodies without forwarding or breaking subsequent requests', async t => {
  let received = [];
  const next = http.createServer((request, response) => {
    const chunks = [];
    request.on('data', chunk => chunks.push(chunk));
    request.on('end', () => {
      received.push(Buffer.concat(chunks).length);
      response.writeHead(200, { 'Content-Type': 'application/json' });
      response.end('{"ok":true}');
    });
  });
  const nextOrigin = await listen(next);
  const front = createServer({ backend: nextOrigin, nextOrigin });
  const origin = await listen(front);
  t.after(async () => { await close(front); await close(next); });
  const path = '/api/v1/meters/synthetic/readings';
  const oversized = await fetch(origin + path, { method: 'POST', body: 'x'.repeat(2_900_001) });
  assert.equal(oversized.status, 413);
  const problem = await oversized.json();
  assert.equal(problem.title, 'payload_too_large');
  assert.equal(problem.traceId, oversized.headers.get('x-correlation-id'));
  const chunked = await new Promise((resolve, reject) => {
    const request = http.request(origin + path, { method: 'POST' }, response => {
      response.resume();
      response.on('end', () => resolve(response.statusCode));
    });
    request.on('error', reject);
    request.write(Buffer.alloc(1_500_000));
    request.end(Buffer.alloc(1_500_000));
  });
  assert.equal(chunked, 413);
  assert.deepEqual(received, []);
  const boundary = await fetch(origin + path, { method: 'POST', body: 'x'.repeat(2_900_000) });
  assert.equal(boundary.status, 200);
  await boundary.arrayBuffer();
  assert.deepEqual(await (await fetch(origin + path)).json(), { ok: true });
  assert.deepEqual(received, [2_900_000, 0]);
});

test('only the verified App Service profile sets the frontend HSTS policy', async t => {
  const policy = "script-src 'nonce-synthetic'; frame-ancestors 'none'";
  const next = http.createServer((request, response) => {
    response.writeHead(request.url === '/sign-in' ? 200 : 401, {
      'Strict-Transport-Security': 'max-age=0',
      ...(request.url === '/sign-in' && { 'Content-Security-Policy': policy }),
    });
    response.end();
  });
  const nextOrigin = await listen(next);
  const hosted = createServer({ backend: 'https://backend.example.test', nextOrigin,
    env: { WEBSITE_INSTANCE_ID: 'test-worker', Hosting__AppServiceHttpsOnly: 'true' } });
  const local = createServer({ backend: nextOrigin, nextOrigin, env: { AUTH_MODE: 'Local' } });
  const hostedOrigin = await listen(hosted);
  const localOrigin = await listen(local);
  t.after(async () => { await close(hosted); await close(local); await close(next); });
  for (const [origin, forwarded, hsts] of [
    [hostedOrigin, 'http', 'max-age=2592000'],
    [localOrigin, 'https', null],
  ]) {
    const headers = { 'X-Forwarded-Proto': forwarded };
    const page = await fetch(`${origin}/sign-in`, { headers });
    assert.equal(page.status, 200);
    assert.equal(page.headers.get('strict-transport-security'), hsts);
    assert.equal(page.headers.get('content-security-policy'), policy);
    assert.equal(page.headers.get('x-content-type-options'), 'nosniff');
    assert.equal(page.headers.get('referrer-policy'), 'no-referrer');
    const api = await fetch(`${origin}/api/v1/me`, { headers });
    assert.equal(api.status, 401);
    assert.equal(api.headers.get('strict-transport-security'), hsts);
    assert.equal(api.headers.get('content-security-policy'), null);
  }
});

test('the frontend App Service opt-in rejects an invalid or insecure hosting configuration', () => {
  const env = { WEBSITE_INSTANCE_ID: 'test-worker', Hosting__AppServiceHttpsOnly: 'true' };
  const https = 'https://backend.example.test';
  for (const [backend, settings] of [
    [https, { ...env, Hosting__AppServiceHttpsOnly: 'invalid' }],
    [https, { ...env, WEBSITE_INSTANCE_ID: '' }],
    [https, { ...env, AUTH_MODE: 'Local' }],
    ['http://backend.example.test', env],
  ]) {
    assert.throws(() => createServer({ backend, env: settings }), /Hosting__AppServiceHttpsOnly/);
  }
});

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
for (const nextProxy of [false, true]) test(`an unreachable ${nextProxy ? 'Next.js' : 'backend'} returns a safe correlated 502`, async t => {
  const unavailable = http.createServer();
  const url = await listen(unavailable); await close(unavailable);
  const server = createServer({ root: '.', backend: url, config: {}, nextOrigin: nextProxy ? url : undefined });
  const origin = await listen(server);
  t.after(() => close(server));
  const log = t.mock.method(console, 'error', () => {});
  const references = [];
  for (const method of ['GET', 'HEAD']) {
    const result = await fetch(`${origin}/api/v1/me`, {
      method, headers: { 'X-Correlation-ID': 'untrusted-client-reference' },
    });
    assert.equal(result.status, 502);
    assert.equal(result.headers.get('content-type'), 'application/problem+json');
    assert.equal(result.headers.get('cache-control'), 'no-store');
    const traceId = result.headers.get('x-correlation-id');
    assert.ok(traceId);
    assert.notEqual(traceId, 'untrusted-client-reference');
    references.push(traceId);
    if (method === 'HEAD') assert.equal(await result.text(), '');
    else assert.deepEqual(await result.json(), {
      type: 'about:blank', title: 'Bad Gateway', status: 502, traceId,
      detail: nextProxy ? 'The frontend is starting. Retry shortly.' : 'The backend is unavailable. Check backend health and retry.',
    });
    assert.deepEqual(log.mock.calls.at(-1).arguments, ['Frontend request failed', {
      boundary: nextProxy ? 'frontend' : 'api', traceId, errorType: 'Error', code: 'ECONNREFUSED',
    }]);
  }
  assert.notEqual(references[0], references[1]);
  assert.equal(log.mock.callCount(), 2);
});
for (const nextProxy of [false, true]) test(`an interrupted ${nextProxy ? 'Next.js' : 'backend'} stream retains upstream correlation in safe logs`, { timeout: 5000 }, async t => {
  let upstreamResponse;
  const upstream = http.createServer((request, response) => {
    upstreamResponse = response;
    response.writeHead(200, { 'Content-Type': 'text/plain', 'X-Correlation-ID': 'synthetic-stream-reference' });
    response.write('partial response');
  });
  const url = await listen(upstream);
  const server = createServer({ backend: url, nextOrigin: nextProxy ? url : undefined });
  const origin = await listen(server);
  t.after(async () => { await close(server); await close(upstream); });
  let recordFailure;
  const failure = new Promise(resolve => { recordFailure = resolve; });
  t.mock.method(console, 'error', (...args) => recordFailure(args));
  const interrupted = new Promise((resolve, reject) => {
    http.get(`${origin}/api/v1/test`, response => {
      assert.equal(response.statusCode, 200);
      assert.equal(response.headers['x-correlation-id'], 'synthetic-stream-reference');
      response.on('data', () => upstreamResponse.destroy());
      response.on('aborted', resolve);
      response.on('error', () => {});
    }).on('error', reject);
  });
  const [, logged] = await Promise.all([interrupted, failure]);
  assert.equal(logged[0], 'Frontend request failed');
  assert.equal(logged[1].boundary, nextProxy ? 'frontend' : 'api');
  assert.equal(logged[1].traceId, 'synthetic-stream-reference');
  assert.equal(logged[1].errorType, 'Error');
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
  const server = createServer({ nextOrigin, backend: 'http://backend:8080' });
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
test('the production listener rejects plaintext without explicit opt-in', () => {
  const result = spawnSync(process.execPath, ['server.cjs'], {
    cwd: __dirname,
    env: { ...process.env, NODE_ENV: 'production', ALLOW_INSECURE_HTTP: '' },
    encoding: 'utf8',
    timeout: 5000,
  });
  assert.notEqual(result.status, 0);
  assert.match(result.stderr, /Plain HTTP requires explicit configuration/);
});
