// @vitest-environment node
import { GET, HEAD, POST } from "./route";

const api = {
  params: Promise.resolve({ surface: "api", path: ["v1", "test"] }),
};

afterEach(() => {
  vi.unstubAllEnvs();
  vi.unstubAllGlobals();
});

test("forwards the query, body, session and CSRF, and keeps upstream status and cookies", async () => {
  vi.stubEnv("BACKEND_BASE_URL", "https://backend.test:8443");
  const problem = { title: "duplicate", status: 409, traceId: "test-trace" };
  const headers = new Headers({
    "Content-Type": "application/problem+json",
    "X-Correlation-ID": problem.traceId,
  });
  headers.append("Set-Cookie", "first=one; HttpOnly");
  headers.append("Set-Cookie", "second=two; HttpOnly");
  const fetchMock = vi.fn(async (_url: URL, init: RequestInit) => {
    expect(await new Response(init.body).text()).toBe('{"test":true}');
    return new Response(JSON.stringify(problem), { status: 409, headers });
  });
  vi.stubGlobal("fetch", fetchMock);
  const response = await POST(
    new Request("http://frontend.test/api/v1/test?page=2", {
      method: "POST",
      body: '{"test":true}',
      headers: { Cookie: "first=old", "X-CSRF-TOKEN": "test-token" },
    }),
    api,
  );

  const [url, options] = fetchMock.mock.calls[0];
  expect(url.href).toBe("https://backend.test:8443/api/v1/test?page=2");
  const sent = new Headers(options.headers);
  expect(sent.get("cookie")).toBe("first=old");
  expect(sent.get("x-csrf-token")).toBe("test-token");
  expect(response.status).toBe(409);
  expect(response.headers.get("content-type")).toBe("application/problem+json");
  expect(await response.json()).toEqual(problem);
  expect(response.headers.get("x-correlation-id")).toBe("test-trace");
  expect(response.headers.get("cache-control")).toBe("no-store");
  expect(response.headers.getSetCookie()).toEqual([
    "first=one; HttpOnly",
    "second=two; HttpOnly",
  ]);
});

test("defaults to the local HTTP API when no backend URL is configured", async () => {
  const fetchMock = vi.fn(async (url: URL, init: RequestInit) => {
    expect(url.protocol).toBe("http:");
    expect(init.method).toBe("GET");
    return new Response("ok");
  });
  vi.stubGlobal("fetch", fetchMock);
  const response = await GET(
    new Request("http://frontend.test/api/v1/test"),
    api,
  );
  expect(response.status).toBe(200);
  expect(fetchMock.mock.calls[0][0].href).toBe(
    "http://localhost:8080/api/v1/test",
  );
});

test("does not proxy unknown paths", async () => {
  const fetchMock = vi.fn();
  vi.stubGlobal("fetch", fetchMock);
  const unknown = await GET(new Request("http://frontend.test/unknown/path"), {
    params: Promise.resolve({ surface: "unknown", path: ["path"] }),
  });
  expect(unknown.status).toBe(404);
  expect(unknown.headers.get("content-type")).toBe("application/problem+json");
  expect((await unknown.json()).traceId).toBe(
    unknown.headers.get("x-correlation-id"),
  );
  expect(fetchMock).not.toHaveBeenCalled();
});

test.each(["GET", "HEAD"])(
  "%s forwarding failures return correlated problems and sanitized diagnostics",
  async (method) => {
    const privateDetail = "synthetic-private-diagnostic";
    const cause = Object.assign(new Error(privateDetail), {
      code: "ECONNREFUSED",
    });
    vi.stubGlobal(
      "fetch",
      vi.fn().mockRejectedValue(new TypeError(privateDetail, { cause })),
    );
    const log = vi.spyOn(console, "error").mockImplementation(() => {});
    const handler = method === "HEAD" ? HEAD : GET;
    const response = await handler(
      new Request("http://frontend.test/api/v1/test", {
        method,
        headers: { "X-Correlation-ID": "untrusted-client-reference" },
      }),
      api,
    );
    expect(response.status).toBe(502);
    expect(response.headers.get("content-type")).toBe(
      "application/problem+json",
    );
    expect(response.headers.get("cache-control")).toBe("no-store");
    const traceId = response.headers.get("x-correlation-id");
    expect(traceId).toBeTruthy();
    expect(traceId).not.toBe("untrusted-client-reference");
    if (method === "HEAD") {
      expect(await response.text()).toBe("");
    } else {
      expect(await response.json()).toEqual({
        type: "about:blank",
        title: "Bad Gateway",
        status: 502,
        detail: "The backend is unavailable. Check backend health and retry.",
        traceId,
      });
    }
    expect(log).toHaveBeenCalledExactlyOnceWith("Frontend request failed", {
      boundary: "api",
      traceId,
      errorType: "TypeError",
      code: "ECONNREFUSED",
    });
    expect(JSON.stringify(log.mock.calls)).not.toContain(privateDetail);
  },
);

test("invalid upstream configuration fails safely without fetching or logging its values", async () => {
  const privateDetail = "synthetic-private-origin";
  vi.stubEnv("BACKEND_BASE_URL", `https://user:${privateDetail}@backend.test/`);
  const fetchMock = vi.fn();
  vi.stubGlobal("fetch", fetchMock);
  const log = vi.spyOn(console, "error").mockImplementation(() => {});
  const response = await GET(
    new Request("http://frontend.test/api/v1/test"),
    api,
  );
  expect(response.status).toBe(502);
  expect(fetchMock).not.toHaveBeenCalled();
  expect((await response.json()).traceId).toBe(
    response.headers.get("x-correlation-id"),
  );
  expect(JSON.stringify(log.mock.calls)).not.toContain(privateDetail);
  expect(log.mock.calls[0][1]).toMatchObject({ code: "unclassified" });
});

test("production forwards cookies to the configured HTTP backend behind TLS offload", async () => {
  vi.stubEnv("NODE_ENV", "production");
  vi.stubEnv("BACKEND_BASE_URL", "http://backend.test:8080");
  const fetchMock = vi.fn(async (url: URL, init: RequestInit) => {
    expect(url.protocol).toBe("http:");
    expect(init.method).toBe("GET");
    return new Response("ok");
  });
  vi.stubGlobal("fetch", fetchMock);
  const response = await GET(
    new Request("https://frontend.test/api/v1/test", {
      headers: { Cookie: "__Host-buildingops.session=synthetic" },
    }),
    api,
  );
  expect(response.status).toBe(200);
  expect(fetchMock.mock.calls[0][0].href).toBe(
    "http://backend.test:8080/api/v1/test",
  );
  expect(new Headers(fetchMock.mock.calls[0][1].headers).get("cookie")).toBe(
    "__Host-buildingops.session=synthetic",
  );
});
