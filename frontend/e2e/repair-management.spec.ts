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

async function reportRepair(page: Page, title: string, description: string) {
  await page.goto(`/work-orders?buildingId=${building}`);
  const report = page.getByRole("form", { name: "Report a repair" });
  await report.getByLabel("Unit or shared space").selectOption(unit);
  await report.getByLabel("Short title").fill(title);
  await report.getByLabel("What needs repair?").fill(description);
  const created = page.waitForResponse(
    (response) =>
      response.url().endsWith("/api/v1/work-orders") &&
      response.request().method() === "POST",
  );
  await report.getByRole("button", { name: "Submit repair" }).click();
  const response = await created;
  expect(response.status()).toBe(201);
  const { id }: { id: unknown } = await response.json();
  if (typeof id !== "string" || !id)
    throw new Error("Expected the created repair ID.");
  return id;
}

async function changeStatus(page: Page, id: string, target: string) {
  const panel = page.getByRole("region", { name: "Repair management" });
  await panel.getByLabel("Repair status").selectOption(target);
  const saved = page.waitForResponse(
    (response) =>
      response.url().endsWith(`/api/v1/work-orders/${id}/transitions`) &&
      response.request().method() === "POST",
  );
  await panel
    .getByRole("button", { name: "Update status", exact: true })
    .click();
  expect((await saved).status()).toBe(200);
  await expect(panel.getByLabel("Repair status")).toHaveValue(target);
  await expect(
    panel.getByRole("button", { name: "Refresh repair" }),
  ).toBeEnabled();
}

test("SEC-04: repair markup renders as text under a fresh enforced CSP", async ({
  browser,
}, testInfo) => {
  const resident = await signIn(browser, "ana");
  try {
    const title = "Synthetic SEC-04 plain-text repair";
    const description = "Literal <strong>repair details</strong> & estimate.";
    const id = await reportRepair(resident, title, description);
    const path = `/work-orders/${id}?buildingId=${building}`;
    async function readDocumentNonce() {
      const response = await resident.goto(path);
      if (!response) throw new Error("Expected a repair document response.");
      expect(response.status()).toBe(200);
      expect(await response.headerValue("cache-control")).toContain("no-store");
      const policy = await response.headerValue("content-security-policy");
      expect(policy).toContain("frame-ancestors 'none'");
      expect(policy).toContain("object-src 'none'");
      const scriptSources = policy?.match(/(?:^|; )script-src ([^;]+)/)?.[1];
      expect(scriptSources).toContain("'strict-dynamic'");
      expect(scriptSources).not.toMatch(/'unsafe-(?:eval|inline)'/);
      const nonce = scriptSources?.match(/'nonce-([A-Za-z0-9+/=]+)'/)?.[1];
      if (!nonce) throw new Error("Expected a nonce in the enforced policy.");
      const scriptNonces = await resident
        .locator("script:not([src])")
        .evaluateAll((scripts) =>
          scripts.map((script) => (script as HTMLScriptElement).nonce),
        );
      expect(scriptNonces.length).toBeGreaterThan(0);
      expect(new Set(scriptNonces)).toEqual(new Set([nonce]));
      return nonce;
    }

    const firstNonce = await readDocumentNonce();
    expect(await readDocumentNonce()).not.toBe(firstNonce);
    await expect(resident.getByRole("heading", { name: title })).toBeVisible();
    const text = resident.getByText(description, { exact: true });
    await expect(text).toBeVisible();
    await expect(text.locator("strong")).toHaveCount(0);
    await resident.screenshot({
      path: testInfo.outputPath("sec-04-repair-plain-text.png"),
      fullPage: true,
    });
  } finally {
    await resident.close();
  }
});

test("manager overrides persist, stale edits fail, terminal priority preserves timing, and list/detail roles stay scoped", async ({
  browser,
}, testInfo) => {
  const resident = await signIn(browser, "ana");
  const manager = await signIn(browser, "mihai");
  const stale = await signIn(browser, "mihai");
  const admin = await signIn(browser, "radu");
  try {
    const title = `Synthetic manager controls ${Date.now()}`;
    const id = await reportRepair(
      resident,
      title,
      "Synthetic repair for isolated manager-control validation.",
    );
    const route = `/work-orders/${id}?buildingId=${building}`;
    const detailPath = `work-orders/${id}`;

    await manager.goto(`/work-orders?buildingId=${building}`);
    const filters = manager.getByRole("region", { name: "Find a repair" });
    await filters.getByLabel("Search repairs").fill(title);
    await expect(manager.getByRole("link", { name: title })).toBeVisible();
    await manager.getByRole("link", { name: title }).click();
    const panel = manager.getByRole("region", { name: "Repair management" });
    await expect(panel.getByLabel("Repair status")).toHaveValue("Submitted");
    await changeStatus(manager, id, "OnHold");
    await stale.goto(route);
    await expect(stale.getByLabel("Repair status")).toHaveValue("OnHold");
    await changeStatus(manager, id, "Resolved");
    const resolved = (await read(manager, detailPath)).workOrder;

    await panel
      .getByRole("combobox", { name: "Priority", exact: true })
      .selectOption("Urgent");
    const resolvedPrioritySaved = manager.waitForResponse(
      (response) =>
        response.url().endsWith(`/api/v1/work-orders/${id}/priority`) &&
        response.request().method() === "PUT",
    );
    await panel.getByRole("button", { name: "Change priority" }).click();
    expect((await resolvedPrioritySaved).status()).toBe(200);
    await expect(
      panel.getByRole("combobox", { name: "Priority", exact: true }),
    ).toHaveValue("Urgent");
    const priority = (await read(manager, detailPath)).workOrder;
    expect(priority.priority).toBe("Urgent");
    expect(priority.status).toBe("Resolved");
    expect(priority.resolvedAt).toBe(resolved.resolvedAt);
    expect(priority.autoCloseAt).toBe(resolved.autoCloseAt);

    await stale.getByLabel("Repair status").selectOption("Cancelled");
    await stale
      .getByRole("button", { name: "Update status", exact: true })
      .click();
    await expect(stale.getByRole("alert")).toBeVisible();
    await expect(stale.getByLabel("Repair status")).toHaveValue("Cancelled");
    expect((await read(manager, detailPath)).workOrder.status).toBe("Resolved");
    await stale.getByRole("button", { name: "Refresh repair" }).click();
    await expect(stale.getByLabel("Repair status")).toHaveValue("Resolved");

    await changeStatus(manager, id, "Closed");
    await panel
      .getByRole("combobox", { name: "Priority", exact: true })
      .selectOption("High");
    const prioritySaved = manager.waitForResponse(
      (response) =>
        response.url().endsWith(`/api/v1/work-orders/${id}/priority`) &&
        response.request().method() === "PUT",
    );
    await panel.getByRole("button", { name: "Change priority" }).click();
    expect((await prioritySaved).status()).toBe(200);
    const closed = (await read(manager, detailPath)).workOrder;
    expect(closed.status).toBe("Closed");
    expect(closed.priority).toBe("High");
    expect(closed.resolvedAt).toBe(resolved.resolvedAt);
    expect(closed.autoCloseAt).toBeNull();
    await admin.goto(route);
    await expect(admin.getByRole("heading", { name: title })).toBeVisible();
    await expect(admin.getByLabel("Repair status")).toHaveCount(0);
    await expect(
      admin.getByRole("combobox", { name: "Priority", exact: true }),
    ).toHaveCount(0);
    await resident.goto(route);
    await expect(resident.getByRole("heading", { name: title })).toBeVisible();
    await expect(resident.getByLabel("Repair status")).toHaveCount(0);
    await expect(
      resident.getByRole("button", { name: "Reopen repair" }),
    ).toHaveCount(0);

    await changeStatus(manager, id, "InProgress");
    const reopened = (await read(manager, detailPath)).workOrder;
    expect(reopened.resolvedAt).toBeNull();
    expect(reopened.autoCloseAt).toBeNull();
    const map = await read(manager, `buildings/${building}/map`);
    expect(
      map.unitStatuses.find(
        (status: { unitId: string }) => status.unitId === unit,
      ).operationalState,
    ).toBe("UnderMaintenance");
    await changeStatus(manager, id, "Cancelled");
    await changeStatus(manager, id, "Submitted");
    const final = await read(manager, detailPath);
    expect(
      final.history.some(
        (entry: { status: string }) => entry.status === "Closed",
      ),
    ).toBe(true);
    expect(
      final.history.some(
        (entry: { status: string }) => entry.status === "Cancelled",
      ),
    ).toBe(true);
    await manager.screenshot({
      path: testInfo.outputPath("manager-repair-controls.png"),
      fullPage: true,
    });
  } finally {
    await Promise.all(
      [resident, manager, stale, admin].map((page) => page.close()),
    );
  }
});
