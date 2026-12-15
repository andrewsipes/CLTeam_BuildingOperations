// @vitest-environment node
import { GET } from "./route";

afterEach(() => vi.unstubAllEnvs());

test.each(["Local", "Entra"])(
  "public config exposes only %s mode",
  async (mode) => {
    vi.stubEnv("AUTH_MODE", mode);
    vi.stubEnv("ENTRA_WEB_CLIENT_SECRET", "synthetic-not-public");
    const response = await GET();
    expect(response.headers.get("cache-control")).toBe("no-store");
    expect(await response.json()).toEqual({ mode });
  },
);

test("an invalid mode fails closed without disclosing configuration", async () => {
  vi.stubEnv("AUTH_MODE", "synthetic-private-configuration");
  const log = vi.spyOn(console, "error").mockImplementation(() => {});
  const response = await GET();
  expect(response.status).toBe(500);
  expect(response.headers.get("content-type")).toBe("application/problem+json");
  expect(response.headers.get("cache-control")).toBe("no-store");
  const traceId = response.headers.get("x-correlation-id");
  expect(traceId).toBeTruthy();
  expect(await response.json()).toEqual({
    type: "about:blank",
    title: "Internal Server Error",
    status: 500,
    detail: "Application configuration is incomplete.",
    traceId,
  });
  expect(log).toHaveBeenCalledExactlyOnceWith("Frontend request failed", {
    boundary: "configuration",
    traceId,
    errorType: "Error",
    code: "unclassified",
  });
});
