const http = require('node:http');
const https = require('node:https');
const fs = require('node:fs/promises');
const { createReadStream, readFileSync } = require('node:fs');
const path = require('node:path');
const { pipeline } = require('node:stream');

const { environmentConfig } = require('./runtime-config.cjs');
const mime = { '.html': 'text/html; charset=utf-8', '.js': 'text/javascript; charset=utf-8',
  '.css': 'text/css; charset=utf-8', '.json': 'application/json', '.svg': 'image/svg+xml',
  '.png': 'image/png', '.ico': 'image/x-icon', '.txt': 'text/plain; charset=utf-8', '.woff2': 'font/woff2' };
const hopByHop = new Set(['connection', 'keep-alive', 'proxy-authenticate', 'proxy-authorization',
  'te', 'trailer', 'transfer-encoding', 'upgrade']);
function end(response, status, message) {
  response.writeHead(status, { 'Content-Type': 'text/plain; charset=utf-8', 'Cache-Control': 'no-store' });
  response.end(message);
}
function cleanHeaders(headers) {
  const excluded = new Set([...hopByHop, ...(headers.connection || '').toLowerCase().split(',').map(s => s.trim())]);
  return Object.fromEntries(Object.entries(headers).filter(([name]) => !excluded.has(name.toLowerCase())));
}
function createServer({ root = '.', backend, config, tls, nextOrigin }) {
  const base = path.resolve(root);
  const target = new URL(backend);
  if (!['http:', 'https:'].includes(target.protocol) || target.pathname !== '/' || target.username || target.password)
    throw new Error('BACKEND_BASE_URL must be an HTTP(S) origin without credentials or a path.');
  const transport = target.protocol === 'https:' ? https : http;
  const listener = tls ? https : http;
  return listener.createServer({ ...tls, requestTimeout: 120000, headersTimeout: 15000 }, async (request, response) => {
    response.setHeader('X-Content-Type-Options', 'nosniff');
    response.setHeader('Referrer-Policy', 'no-referrer');
    response.setHeader('X-Frame-Options', 'DENY');
    if (!nextOrigin) response.setHeader('Content-Security-Policy', "default-src 'self'; connect-src 'self'; frame-src 'none'; img-src 'self' data:; style-src 'self'; object-src 'none'; base-uri 'self'; frame-ancestors 'none'");
    if (request.socket.encrypted) response.setHeader('Strict-Transport-Security', 'max-age=31536000');
    let pathname, incoming;
    try { incoming = new URL(request.url, 'http://localhost'); pathname = decodeURIComponent(incoming.pathname); }
    catch { end(response, 400, 'Invalid request path.'); return; }
    if (nextOrigin) {
      const destination = new URL(nextOrigin);
      destination.pathname = incoming.pathname;
      destination.search = incoming.search;
      const upstream = http.request(destination, {
        method: request.method,
        headers: { ...cleanHeaders(request.headers),
          'x-forwarded-host': request.headers.host,
          'x-forwarded-proto': request.socket.encrypted ? 'https' : 'http' },
      }, result => {
        response.writeHead(result.statusCode, cleanHeaders(result.headers));
        pipeline(result, response, () => {});
      });
      upstream.on('error', () => {
        if (!response.headersSent) end(response, 502, 'The frontend is starting. Retry shortly.');
        else response.destroy();
      });
      request.on('aborted', () => upstream.destroy());
      request.on('error', () => upstream.destroy());
      response.on('close', () => { if (!response.writableFinished) upstream.destroy(); });
      request.pipe(upstream);
      return;
    }
    if (['/api/', '/openapi/', '/health/'].some(prefix => pathname.startsWith(prefix))) {
      const upstreamUrl = new URL(target);
      upstreamUrl.pathname = incoming.pathname;
      upstreamUrl.search = incoming.search;
      const upstream = transport.request(upstreamUrl, {
        method: request.method, headers: { ...cleanHeaders(request.headers), host: target.host },
      }, result => {
        response.writeHead(result.statusCode, { ...cleanHeaders(result.headers), 'cache-control': 'no-store' });
        pipeline(result, response, error => { if (error) console.error('API response stream failed:', error.code); });
      });
      upstream.setTimeout(30000, () => upstream.destroy(new Error('API request timeout')));
      upstream.on('error', error => {
        console.error('API connection failed:', error.code || 'timeout');
        if (!response.headersSent) end(response, 502, 'The backend is unavailable. Check backend health and retry.');
        else response.destroy();
      });
      request.on('aborted', () => upstream.destroy());
      request.on('error', error => { console.error('API request stream failed:', error.code); upstream.destroy(); });
      response.on('close', () => { if (!response.writableFinished) upstream.destroy(); });
      request.pipe(upstream);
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
      else pipeline(createReadStream(file), response, error => { if (error) console.error('Asset stream failed:', error.code); });
    } catch (error) {
      if (error.code === 'ENOENT' || error.code === 'ENOTDIR') end(response, 404, 'Not found.');
      else { console.error('Asset read failed:', error.code); end(response, 500, 'Asset could not be read.'); }
    }
  });
}
if (require.main === module) {
  const port = Number(process.env.PORT || 8090);
  const certificatePath = process.env.TLS_CERT_FILE;
  const keyPath = process.env.TLS_KEY_FILE;
  if (Boolean(certificatePath) !== Boolean(keyPath))
    throw new Error('TLS_CERT_FILE and TLS_KEY_FILE must both be configured to enable frontend HTTPS.');
  const tls = certificatePath ? {
    cert: readFileSync(certificatePath), key: readFileSync(keyPath), minVersion: 'TLSv1.2',
  } : undefined;
  if (!tls && process.env.NODE_ENV === 'production' && process.env.ALLOW_INSECURE_HTTP !== 'true')
    throw new Error('Plain HTTP is allowed only for the local Compose environment.');
  if (process.argv.includes('--health-check')) {
    const protocol = tls ? 'https' : 'http';
    fetch(`${protocol}://localhost:${port}/health/ready`, { signal: AbortSignal.timeout(4000) })
      .then(result => { process.exitCode = result.ok ? 0 : 1; })
      .catch(() => { process.exitCode = 1; });
  } else {
    environmentConfig(process.env);
    const { spawn } = require('node:child_process');
    const nextPort = Number(process.env.NEXT_INTERNAL_PORT || 3000);
    const next = spawn(process.execPath, [path.join(__dirname, 'server.js')], {
      env: { ...process.env, HOSTNAME: '127.0.0.1', PORT: String(nextPort) },
      stdio: 'inherit',
    });
    const server = createServer({ backend: process.env.BACKEND_BASE_URL || 'http://localhost:8080',
      nextOrigin: `http://127.0.0.1:${nextPort}`, tls });
    server.listen(port, '0.0.0.0', () =>
      console.log(`Building Operations ${tls ? 'HTTPS' : 'HTTP'} frontend listening on port ${port} (Next.js upstream 127.0.0.1:${nextPort} is internal)`));
    const stop = () => { next.kill('SIGTERM'); server.close(() => process.exit(0)); };
    server.on('error', error => { console.error('Frontend host failed:', error.message); next.kill('SIGTERM'); process.exitCode = 1; });
    next.on('error', error => { console.error('Next.js failed to start:', error.message); server.close(() => process.exit(1)); });
    next.on('exit', code => server.close(() => process.exit(code ?? 1)));
    process.on('SIGTERM', stop); process.on('SIGINT', stop);
  }
}
module.exports = { createServer, environmentConfig };
