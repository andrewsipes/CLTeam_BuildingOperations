import { expect, test, type Browser, type Page } from "@playwright/test";

const building = "53000000-0000-0000-0000-000000000001";
const unit = "53000000-0000-0000-0000-0000000003f8";

async function signIn(browser: Browser, username: string) {
  const { SIGNATURE_BASE_URL, DEMO_PASSWORD } = process.env;
  if (!SIGNATURE_BASE_URL || !DEMO_PASSWORD)
    throw new Error("Disposable localhost origin and demo password required.");
  const origin = new URL(SIGNATURE_BASE_URL);
  if (origin.protocol !== "http:" || origin.hostname !== "localhost")
    throw new Error("Run only against a disposable localhost fixture.");
  const page = await browser.newPage({ baseURL: origin.origin });
  await page.goto("/sign-in");
  const form = page.getByRole("form", { name: "Sign in" });
  await form.getByLabel("Username").fill(username);
  await form.getByLabel("Password").fill(DEMO_PASSWORD);
  await form.getByRole("button", { name: "Sign in" }).press("Enter");
  await expect(
    page.getByRole("navigation", { name: "Main navigation" }),
  ).toBeVisible();
  return page;
}

async function read(page: Page, path: string) {
  return page.evaluate(async (path) => {
    const response = await fetch(`/api/v1/${path}`, { cache: "no-store" });
    if (!response.ok) throw new Error(`Read failed: ${response.status}`);
    return response.json();
  }, path);
}

async function editor(page: Page) {
  await page.goto(`/properties?buildingId=${building}`);
  const selector = page.getByRole("combobox", {
    name: "Unit to edit",
    exact: true,
  });
  await expect(
    selector.getByRole("option", { name: "4B", exact: true }),
  ).toHaveCount(1);
  await selector.selectOption(unit);
  const form = page.getByRole("form", { name: "Set unit availability" });
  await expect(form).toBeVisible();
  return form;
}

test("M2-02: availability persists, stale edits cannot overwrite it, and role privacy holds", async ({
  browser,
}, testInfo) => {
  const manager = await signIn(browser, "mihai");
  const second = await signIn(browser, "mihai");
  const resident = await signIn(browser, "ana");
  const admin = await signIn(browser, "radu");
  try {
    await manager.route("**/*.css", async (route) => {
      const response = await route.fetch();
      await route.fulfill({
        response,
        body: `${await response.text()}\n.floor-map .unit-operation { font-family: monospace; font-size: 16px; }`,
      });
    });
    const path = `buildings/${building}/units/${unit}/availability`;
    const baseline = await read(manager, `buildings/${building}/map`);
    const before = baseline.unitStatuses.find(
      (status: { unitId: string }) => status.unitId === unit,
    );
    expect(before).toBeDefined();
    const form = await editor(manager);
    const stale = await editor(second);
    await form.getByLabel("Unavailable", { exact: true }).check();
    await form
      .getByLabel("Unavailability reason")
      .fill("Synthetic maintenance closure");
    const saved = manager.waitForResponse(
      (response) =>
        response.url().endsWith(`/api/v1/${path}`) &&
        response.request().method() === "PUT",
    );
    await form.getByRole("button", { name: "Save", exact: true }).click();
    expect((await saved).status()).toBe(200);
    const after = await read(manager, `buildings/${building}/map`);
    expect(
      after.unitStatuses.find(
        (status: { unitId: string }) => status.unitId === unit,
      ),
    ).toEqual({ ...before, operationalState: "Unavailable" });
    expect(JSON.stringify(after)).not.toContain(
      "Synthetic maintenance closure",
    );
    await manager.reload();
    const persisted = await editor(manager);
    await expect(persisted.getByLabel("Unavailability reason")).toHaveValue(
      "Synthetic maintenance closure",
    );
    await expect(
      manager.locator(".floor-map .unit-operation").first(),
    ).toHaveCSS("font-size", "16px");
    await expect
      .poll(() =>
        manager.locator(".floor-map g[data-unit-id]").evaluateAll((groups) =>
          groups.flatMap((group) => {
            const rectangle = group.querySelector("rect");
            const label =
              group.querySelector<SVGTextElement>(".unit-operation");
            const fits =
              rectangle !== null &&
              label !== null &&
              label.getBBox().width <= rectangle.getBBox().width;
            return fits ? [] : [group.textContent];
          }),
        ),
      )
      .toEqual([]);
    await manager.screenshot({
      path: testInfo.outputPath("manager-unavailable.png"),
      fullPage: true,
    });

    await stale.getByLabel("Unavailable", { exact: true }).check();
    await stale
      .getByLabel("Unavailability reason")
      .fill("Stale synthetic edit");
    await stale.getByRole("button", { name: "Save", exact: true }).click();
    await expect(stale.getByRole("alert")).toBeVisible();
    await expect(stale.getByLabel("Unavailability reason")).toHaveValue(
      "Stale synthetic edit",
    );
    expect((await read(manager, path)).reason).toBe(
      "Synthetic maintenance closure",
    );

    const residentMap = await read(resident, `buildings/${building}/map`);
    expect(residentMap.occupiedUnitIds).toBeNull();
    expect(
      residentMap.unitStatuses.every(
        (status: { occupancy: unknown }) => status.occupancy === null,
      ),
    ).toBe(true);
    expect(JSON.stringify(residentMap)).not.toContain(
      "Synthetic maintenance closure",
    );
    expect(
      await resident.evaluate(
        async (path) => (await fetch(`/api/v1/${path}`)).status,
        path,
      ),
    ).toBe(403);
    await admin.goto(`/properties?buildingId=${building}`);
    await expect(
      admin.getByRole("combobox", { name: "Unit to edit", exact: true }),
    ).toHaveCount(0);
    await expect(
      admin.getByRole("region", { name: "Floor layout editor" }),
    ).toHaveCount(0);
    await expect(
      admin.getByRole("form", { name: "Set unit availability" }),
    ).toHaveCount(0);

    await second
      .getByRole("button", {
        name: "Reload availability (discard unsaved changes)",
      })
      .click();
    const current = second.getByRole("form", { name: "Set unit availability" });
    await expect(current.getByLabel("Unavailability reason")).toHaveValue(
      "Synthetic maintenance closure",
    );
    await current.getByLabel("Unavailable", { exact: true }).uncheck();
    const cleared = second.waitForResponse(
      (response) =>
        response.url().endsWith(`/api/v1/${path}`) &&
        response.request().method() === "PUT",
    );
    await current.getByRole("button", { name: "Save", exact: true }).click();
    expect((await cleared).status()).toBe(200);
    expect((await read(manager, path)).reason).toBeNull();
    const restored = await read(manager, `buildings/${building}/map`);
    expect(
      restored.unitStatuses.find(
        (status: { unitId: string }) => status.unitId === unit,
      ),
    ).toEqual(before);
  } finally {
    await Promise.all(
      [manager, second, resident, admin].map((page) => page.close()),
    );
  }
});
