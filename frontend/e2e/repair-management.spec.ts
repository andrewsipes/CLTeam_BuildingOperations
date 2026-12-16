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

test("manager overrides persist, stale edits fail, terminal priority preserves timing, and list/detail roles stay scoped", async ({
  browser,
}, testInfo) => {
  const resident = await signIn(browser, "ana");
  const manager = await signIn(browser, "mihai");
  const stale = await signIn(browser, "mihai");
  const admin = await signIn(browser, "radu");
  try {
    const title = `Synthetic manager controls ${Date.now()}`;
    await resident.goto(`/work-orders?buildingId=${building}`);
    const report = resident.getByRole("form", { name: "Report a repair" });
    await report.getByLabel("Unit or shared space").selectOption(unit);
    await report.getByLabel("Short title").fill(title);
    await report
      .getByLabel("What needs repair?")
      .fill("Synthetic repair for isolated manager-control validation.");
    const created = resident.waitForResponse(
      (response) =>
        response.url().endsWith("/api/v1/work-orders") &&
        response.request().method() === "POST",
    );
    await report.getByRole("button", { name: "Submit repair" }).click();
    const creation = await created;
    expect(creation.status()).toBe(201);
    const { id } = await creation.json();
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
