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
  vi.stubEnv("AUTH_MODE", "invalid");
  const response = await GET();
  expect(response.status).toBe(500);
  expect(await response.text()).toBe(
    "Application configuration is incomplete.",
  );
});
