// @vitest-environment node
import { GET, POST } from "./route";

const api = {
  params: Promise.resolve({ surface: "api", path: ["v1", "test"] }),
};

afterEach(() => {
  vi.unstubAllEnvs();
  vi.unstubAllGlobals();
});

test("forwards the query, body, session and CSRF, and keeps upstream status and cookies", async () => {
  vi.stubEnv("BACKEND_BASE_URL", "https://backend.test:8443");
  const headers = new Headers({ "X-Correlation-ID": "test-trace" });
  headers.append("Set-Cookie", "first=one; HttpOnly");
  headers.append("Set-Cookie", "second=two; HttpOnly");
  const fetchMock = vi.fn(async (_url: URL, init: RequestInit) => {
    expect(await new Response(init.body).text()).toBe('{"test":true}');
    return new Response("conflict", { status: 409, headers });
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

test("does not proxy unknown paths and returns 502 rather than HTML when the API fails", async () => {
  const fetchMock = vi.fn().mockRejectedValue(new Error("unreachable"));
  vi.stubGlobal("fetch", fetchMock);
  const unknown = await GET(new Request("http://frontend.test/unknown/path"), {
    params: Promise.resolve({ surface: "unknown", path: ["path"] }),
  });
  expect(unknown.status).toBe(404);
  expect(fetchMock).not.toHaveBeenCalled();
  const unavailable = await GET(
    new Request("http://frontend.test/api/v1/test"),
    api,
  );
  expect(unavailable.status).toBe(502);
  expect(await unavailable.text()).toContain("The backend is unavailable");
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
