const http = require('node:http');
const https = require('node:https');
const fs = require('node:fs/promises');
const { createReadStream } = require('node:fs');
const path = require('node:path');
const { pipeline } = require('node:stream');

const { environmentConfig } = require('./runtime-config.cjs');
const { createProblem, logFailure } = require('./http-errors.cjs');
const mime = { '.html': 'text/html; charset=utf-8', '.js': 'text/javascript; charset=utf-8',
  '.css': 'text/css; charset=utf-8', '.json': 'application/json', '.svg': 'image/svg+xml',
  '.png': 'image/png', '.ico': 'image/x-icon', '.txt': 'text/plain; charset=utf-8', '.woff2': 'font/woff2' };
const hopByHop = new Set(['connection', 'keep-alive', 'proxy-authenticate', 'proxy-authorization',
  'te', 'trailer', 'transfer-encoding', 'upgrade']);
function end(response, status, message, error, boundary) {
  const problem = createProblem(status, message);
  if (error !== undefined) logFailure(boundary, error, problem.body.traceId);
  response.writeHead(status, problem.headers);
  response.end(JSON.stringify(problem.body));
}
function responseTrace(response) {
  const traceId = response.getHeader('X-Correlation-ID');
  return typeof traceId === 'string' ? traceId : undefined;
}
function cleanHeaders(headers) {
  const excluded = new Set([...hopByHop, ...(headers.connection || '').toLowerCase().split(',').map(s => s.trim())]);
  return Object.fromEntries(Object.entries(headers).filter(([name]) => !excluded.has(name.toLowerCase())));
}
function upstreamResponseHeaders(headers) {
  const result = cleanHeaders(headers);
  // The public frontend, not the upstream, owns its origin's HSTS policy.
  delete result['strict-transport-security'];
  return result;
}
const readingRequestLimit = 2_900_000;
function readingBody(request) {
  if (Number(request.headers['content-length']) > readingRequestLimit) {
    request.resume();
    return Promise.resolve(undefined);
  }
  return new Promise((resolve, reject) => {
    let size = 0, chunks = [];
    function collect(chunk) {
      size += chunk.length;
      if (size > readingRequestLimit) {
        chunks = [];
        request.removeListener('data', collect);
        request.resume();
        resolve(undefined);
      } else chunks.push(chunk);
    }
    request.on('data', collect);
    request.once('end', () => resolve(size <= readingRequestLimit ? Buffer.concat(chunks, size) : undefined));
    request.once('error', reject);
  });
}
function createServer({ root = '.', backend, config, nextOrigin, env = process.env, buildId = env.DELIVERY_BUILD_ID }) {
  const base = path.resolve(root);
  const target = new URL(backend);
  if (!['http:', 'https:'].includes(target.protocol) || target.pathname !== '/' || target.username || target.password)
    throw new Error('BACKEND_BASE_URL must be an HTTP(S) origin without credentials or a path.');
  const { mode } = environmentConfig(env);
  const httpsOnly = env.Hosting__AppServiceHttpsOnly?.trim().toLowerCase();
  if (httpsOnly !== undefined && httpsOnly !== 'true' && httpsOnly !== 'false')
    throw new Error('Hosting__AppServiceHttpsOnly must be true or false.');
  if (httpsOnly === 'true' && (!env.WEBSITE_INSTANCE_ID?.trim() || mode !== 'Entra' || target.protocol !== 'https:'))
    throw new Error('Hosting__AppServiceHttpsOnly requires Azure App Service, Entra authentication, and an HTTPS BACKEND_BASE_URL.');
  const transport = target.protocol === 'https:' ? https : http;
  return http.createServer({ requestTimeout: 120000, headersTimeout: 15000 }, async (request, response) => {
    if (httpsOnly === 'true') response.setHeader('Strict-Transport-Security', 'max-age=2592000');
    response.setHeader('X-Content-Type-Options', 'nosniff');
    response.setHeader('Referrer-Policy', 'no-referrer');
    response.setHeader('X-Frame-Options', 'DENY');
    if (!nextOrigin) response.setHeader('Content-Security-Policy', "default-src 'self'; connect-src 'self'; frame-src 'none'; img-src 'self' data:; style-src 'self'; object-src 'none'; base-uri 'self'; frame-ancestors 'none'");
    let pathname, incoming;
    try { incoming = new URL(request.url, 'http://localhost'); pathname = decodeURIComponent(incoming.pathname); }
    catch { end(response, 400, 'Invalid request path.'); return; }
    if (pathname === '/health/live' && buildId)
      response.setHeader('X-Frontend-Build', buildId);
    let body;
    if (request.method === 'POST' && /^\/api\/v1\/meters\/[^/]+\/readings\/?$/i.test(pathname)) {
      try { body = await readingBody(request); }
      catch (error) {
        logFailure('frontend', error, responseTrace(response));
        if (!response.destroyed) end(response, 400, 'The request body could not be read.');
        return;
      }
      if (!body) {
        const problem = createProblem(413, 'The request body exceeds the allowed size.');
        problem.body.title = 'payload_too_large';
        response.writeHead(413, problem.headers);
        response.end(JSON.stringify(problem.body));
        return;
      }
    }
    if (nextOrigin) {
      const destination = new URL(nextOrigin);
      destination.pathname = incoming.pathname;
      destination.search = incoming.search;
      const upstream = http.request(destination, {
        method: request.method,
        // Early rejected uploads can close Next's socket after its response.
        agent: false,
        headers: { ...cleanHeaders(request.headers),
          'x-forwarded-host': request.headers.host,
          'x-forwarded-proto': 'http' },
      }, result => {
        response.writeHead(result.statusCode, upstreamResponseHeaders(result.headers));
        pipeline(result, response, error => { if (error) logFailure('frontend', error, responseTrace(response)); });
      });
      upstream.on('error', error => {
        if (!response.headersSent) end(response, 502, 'The frontend is starting. Retry shortly.', error, 'frontend');
        else { logFailure('frontend', error, responseTrace(response)); response.destroy(); }
      });
      request.on('aborted', () => upstream.destroy());
      request.on('error', error => { logFailure('frontend', error, responseTrace(response)); upstream.destroy(); });
      response.on('close', () => { if (!response.writableFinished) upstream.destroy(); });
      if (body) upstream.end(body); else request.pipe(upstream);
      return;
    }
    if (['/api/', '/openapi/', '/health/'].some(prefix => pathname.startsWith(prefix))) {
      const upstreamUrl = new URL(target);
      upstreamUrl.pathname = incoming.pathname;
      upstreamUrl.search = incoming.search;
      const upstream = transport.request(upstreamUrl, {
        method: request.method, headers: { ...cleanHeaders(request.headers), host: target.host },
      }, result => {
        response.writeHead(result.statusCode, { ...upstreamResponseHeaders(result.headers), 'cache-control': 'no-store' });
        pipeline(result, response, error => { if (error) logFailure('api', error, responseTrace(response)); });
      });
      upstream.setTimeout(30000, () => upstream.destroy(new Error('API request timeout')));
      upstream.on('error', error => {
        if (!response.headersSent) end(response, 502, 'The backend is unavailable. Check backend health and retry.', error, 'api');
        else { logFailure('api', error, responseTrace(response)); response.destroy(); }
      });
      request.on('aborted', () => upstream.destroy());
      request.on('error', error => { logFailure('api', error, responseTrace(response)); upstream.destroy(); });
      response.on('close', () => { if (!response.writableFinished) upstream.destroy(); });
      if (body) upstream.end(body); else request.pipe(upstream);
      return;
    }
    if (!['GET', 'HEAD'].includes(request.method)) {
      response.setHeader('Allow', 'GET, HEAD'); end(response, 405, 'Method not allowed.'); return;
    }
    if (pathname === '/config.json') {
      const content = JSON.stringify(config);
      response.writeHead(200, { 'Content-Type': 'application/json', 'Cache-Control': 'no-store',
        'Content-Length': Buffer.byteLength(content) });
      response.end(request.method === 'HEAD' ? undefined : content); return;
    }
    const file = path.resolve(base, `.${pathname === '/' ? '/index.html' : pathname}`);
    if (!file.startsWith(`${base}${path.sep}`) || pathname.includes('\0')) {
      end(response, 403, 'Invalid asset path.'); return;
    }
    try {
      const stat = await fs.stat(file);
      if (!stat.isFile() || file.endsWith('.map')) { end(response, 404, 'Not found.'); return; }
      response.writeHead(200, { 'Content-Type': mime[path.extname(file)] || 'application/octet-stream',
        'Cache-Control': pathname.startsWith('/static/') ? 'public, max-age=31536000, immutable' : 'no-cache',
        'Content-Length': stat.size });
      if (request.method === 'HEAD') response.end();
      else pipeline(createReadStream(file), response, error => { if (error) logFailure('frontend', error, responseTrace(response)); });
    } catch (error) {
      if (error.code === 'ENOENT' || error.code === 'ENOTDIR') end(response, 404, 'Not found.');
      else end(response, 500, 'Asset could not be read.', error, 'frontend');
    }
  });
}
if (require.main === module) {
  const port = Number(process.env.PORT || 8090);
  if (process.env.NODE_ENV === 'production' && process.env.ALLOW_INSECURE_HTTP !== 'true')
    throw new Error('Plain HTTP requires explicit configuration for local Compose or a trusted TLS-terminating edge.');
  if (process.argv.includes('--health-check')) {
    fetch(`http://localhost:${port}/health/ready`, { signal: AbortSignal.timeout(4000) })
      .then(result => { process.exitCode = result.ok ? 0 : 1; })
      .catch(() => { process.exitCode = 1; });
  } else {
    const { spawn } = require('node:child_process');
    const nextPort = Number(process.env.NEXT_INTERNAL_PORT || 3000);
    const server = createServer({ backend: process.env.BACKEND_BASE_URL || 'http://localhost:8080',
      nextOrigin: `http://127.0.0.1:${nextPort}` });
    const next = spawn(process.execPath, [path.join(__dirname, 'server.js')], {
      env: { ...process.env, HOSTNAME: '127.0.0.1', PORT: String(nextPort) },
      stdio: 'inherit',
    });
    server.listen(port, '0.0.0.0', () =>
      console.log(`Building Operations HTTP frontend listening on port ${port} (Next.js upstream 127.0.0.1:${nextPort} is internal)`));
    const stop = () => { next.kill('SIGTERM'); server.close(() => process.exit(0)); };
    server.on('error', error => { console.error('Frontend host failed:', error.message); next.kill('SIGTERM'); process.exitCode = 1; });
    next.on('error', error => { console.error('Next.js failed to start:', error.message); server.close(() => process.exit(1)); });
    next.on('exit', code => server.close(() => process.exit(code ?? 1)));
    process.on('SIGTERM', stop); process.on('SIGINT', stop);
  }
}
module.exports = { createServer, environmentConfig };
