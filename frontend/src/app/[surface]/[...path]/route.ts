import { createProblem, logFailure } from "../../../../http-errors.cjs";

const surfaces = new Set(["api", "health", "openapi"]);
const hopByHop = [
  "connection",
  "keep-alive",
  "proxy-authenticate",
  "proxy-authorization",
  "te",
  "trailer",
  "transfer-encoding",
  "upgrade",
];

function forwardedHeaders(source: Headers) {
  const headers = new Headers(source);
  const connection = source.get("connection")?.split(",") ?? [];
  for (const header of [...hopByHop, ...connection]) {
    if (header.trim()) headers.delete(header.trim());
  }
  return headers;
}

async function forward(
  request: Request,
  context: { params: Promise<{ surface: string; path: string[] }> },
) {
  const { surface } = await context.params;
  if (!surfaces.has(surface)) {
    const problem = createProblem(404, "Not found.");
    return new Response(
      request.method === "HEAD" ? null : JSON.stringify(problem.body),
      { status: 404, headers: problem.headers },
    );
  }

  const incoming = new URL(request.url);
  const headers = forwardedHeaders(request.headers);
  headers.delete("host");
  headers.set("accept-encoding", "identity");
  try {
    const target = new URL(
      process.env.BACKEND_BASE_URL || "http://localhost:8080",
    );
    if (
      !["http:", "https:"].includes(target.protocol) ||
      target.username ||
      target.password ||
      target.pathname !== "/" ||
      target.search ||
      target.hash
    ) {
      throw new Error("BACKEND_BASE_URL must be an HTTP(S) origin.");
    }
    target.pathname = incoming.pathname;
    target.search = incoming.search;
    const options: RequestInit & { duplex?: "half" } = {
      method: request.method,
      headers,
      redirect: "manual",
      cache: "no-store",
      signal: AbortSignal.any([request.signal, AbortSignal.timeout(30_000)]),
    };
    if (request.body) {
      options.body = request.body;
      options.duplex = "half";
    }
    const upstream = await fetch(target, options);
    const responseHeaders = forwardedHeaders(upstream.headers);
    responseHeaders.delete("content-encoding");
    responseHeaders.delete("content-length");
    responseHeaders.set("cache-control", "no-store");
    return new Response(upstream.body, {
      status: upstream.status,
      headers: responseHeaders,
    });
  } catch (error) {
    const problem = createProblem(
      502,
      "The backend is unavailable. Check backend health and retry.",
    );
    logFailure("api", error, problem.body.traceId);
    return new Response(
      request.method === "HEAD" ? null : JSON.stringify(problem.body),
      { status: 502, headers: problem.headers },
    );
  }
}

export {
  forward as GET,
  forward as HEAD,
  forward as POST,
  forward as PUT,
  forward as PATCH,
  forward as DELETE,
  forward as OPTIONS,
};
