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
  if (!surfaces.has(surface)) return new Response("Not found", { status: 404 });

  const incoming = new URL(request.url);
  const headers = forwardedHeaders(request.headers);
  headers.delete("host");
  headers.set("accept-encoding", "identity");
  try {
    const target = new URL(process.env.BACKEND_URL ?? "https://backend:8443");
    if (
      !["http:", "https:"].includes(target.protocol) ||
      target.username ||
      target.password ||
      target.pathname !== "/" ||
      target.search ||
      target.hash
    ) {
      throw new Error("BACKEND_URL must be an HTTP(S) origin.");
    }
    if (process.env.NODE_ENV === "production" && target.protocol !== "https:") {
      throw new Error("Production cookie sessions require an HTTPS backend.");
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
    console.error("API forwarding failed:", error);
    return new Response(
      "The backend is unavailable. Check backend health and retry.",
      {
        status: 502,
        headers: { "Cache-Control": "no-store" },
      },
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
