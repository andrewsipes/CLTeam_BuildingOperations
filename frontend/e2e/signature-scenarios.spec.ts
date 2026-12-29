import { randomUUID } from "node:crypto";
import { readFile } from "node:fs/promises";
import {
  expect,
  test,
  type Browser,
  type Locator,
  type Page,
  type Response,
} from "@playwright/test";

const building = "53000000-0000-0000-0000-000000000001";
const unit = "53000000-0000-0000-0000-0000000003f8";
const phone = { width: 360, height: 800 };
const tablet = { width: 768, height: 1024 };
const desktop = { width: 1440, height: 900 };
const staffViewports = [
  ["tablet", tablet],
  ["desktop", desktop],
] as const;
const photo = Buffer.from(
  "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAusB9Wl6vVkAAAAASUVORK5CYII=",
  "base64",
);

function fixture() {
  const { SIGNATURE_BASE_URL, DEMO_PASSWORD, DEMO_REFERENCE_DATE } =
    process.env;
  if (!SIGNATURE_BASE_URL || !DEMO_PASSWORD || !DEMO_REFERENCE_DATE) {
    throw new Error(
      "Set SIGNATURE_BASE_URL, DEMO_PASSWORD and DEMO_REFERENCE_DATE for disposable PX-08 data.",
    );
  }
  const url = new URL(SIGNATURE_BASE_URL);
  if (
    url.protocol !== "http:" ||
    url.hostname !== "localhost" ||
    url.href !== `${url.origin}/`
  ) {
    throw new Error(
      "Run signature scenarios only on a disposable HTTP localhost origin.",
    );
  }
  if (
    !/^\d{4}-\d{2}-\d{2}$/.test(DEMO_REFERENCE_DATE) ||
    Number.isNaN(Date.parse(`${DEMO_REFERENCE_DATE}T00:00:00Z`))
  ) {
    throw new Error(
      "DEMO_REFERENCE_DATE must be the seed date in yyyy-MM-dd format.",
    );
  }
  return {
    origin: url.origin,
    password: DEMO_PASSWORD,
    reference: new Date(`${DEMO_REFERENCE_DATE}T00:00:00Z`),
  };
}

async function readJson<T>(page: Page, path: string): Promise<T> {
  return page.evaluate(async (path) => {
    const response = await fetch(`/api/v1/${path}`, { cache: "no-store" });
    if (!response.ok)
      throw new Error(`GET ${path} returned ${response.status}.`);
    return response.json();
  }, path);
}

async function signIn(
  browser: Browser,
  settings: ReturnType<typeof fixture>,
  name: string,
  role: string,
) {
  const mobile = role === "Resident" || role === "Technician";
  const page = await browser.newPage({
    baseURL: settings.origin,
    viewport: mobile ? phone : tablet,
    isMobile: mobile,
    hasTouch: mobile,
  });
  await page.goto("/sign-in");
  await expect(page).toHaveURL(`${settings.origin}/sign-in`);
  page.on("response", (response) => {
    if (response.status() !== 429) return;
    const url = new URL(response.url());
    if (url.origin === settings.origin && url.pathname.startsWith("/api/v1/")) {
      console.warn(
        `Signature scenario: ${response.request().method()} ${url.pathname} returned 429.`,
      );
    }
  });
  const form = page.getByRole("form", { name: "Sign in" });
  await form.getByLabel("Username").fill(name);
  await form.getByLabel("Password").fill(settings.password);
  await form.getByRole("button", { name: "Sign in" }).press("Enter");
  await expect(
    page.getByRole("navigation", { name: "Main navigation" }),
  ).toBeVisible();
  const account = await readJson<{ id: string; roles: { role: string }[] }>(
    page,
    "me",
  );
  expect(account.roles.map((grant) => grant.role)).toContain(role);
  return { page, id: account.id };
}

async function expectPageFits(page: Page, width: number, label: string) {
  await expect
    .poll(
      () =>
        page.evaluate(() => ({
          viewport: document.documentElement.clientWidth,
          content: document.documentElement.scrollWidth,
        })),
      {
        message: `${label} should fit within ${width} CSS pixels without page-level scrolling`,
      },
    )
    .toEqual({ viewport: width, content: width });
}

async function openBuildingPage(page: Page, path: string) {
  await page.goto(`${path}?buildingId=${building}`);
  const scope = page.getByRole("combobox", { name: "Selected building" });
  await expect(scope).toHaveValue(building);
  await expect(scope.locator("option:checked")).toHaveText("Aurora Residence");
  await expect(page.getByRole("main")).toBeVisible();
}

async function write(
  page: Page,
  method: string,
  path: string,
  submit: () => Promise<void>,
  status: number,
) {
  const [response] = await Promise.all([
    page.waitForResponse(
      (r) =>
        new URL(r.url()).pathname === `/api/v1/${path}` &&
        r.request().method() === method,
    ),
    submit(),
  ]);
  expect(response.status(), `${method} ${path}`).toBe(status);
  return response;
}

function submit(form: Locator, name = "Save") {
  return () => form.getByRole("button", { name, exact: true }).press("Enter");
}

async function transition(
  page: Page,
  id: string,
  label: string,
  status: string,
) {
  await write(
    page,
    "POST",
    `work-orders/${id}/transitions`,
    submit(page.getByRole("form", { name: label, exact: true }), label),
    200,
  );
  await expect(
    page.getByText(`Status: ${status}`, { exact: true }),
  ).toBeVisible();
}

async function readNotifications(page: Page) {
  const items: {
    id: string;
    userAccountId: string;
    resourceId: string;
    kind: string;
  }[] = [];
  for (let pageNumber = 1; ; pageNumber++) {
    const data = await readJson<{ items: typeof items; total: number }>(
      page,
      `notifications?page=${pageNumber}&pageSize=100`,
    );
    items.push(...data.items);
    if (items.length >= data.total || !data.items.length) break;
  }
  return items;
}

async function expectNotifications(
  page: Page,
  accountId: string,
  expectations: { kind: string; resourceId: string; minimum: number }[],
) {
  await expect
    .poll(
      async () => {
        const items = await readNotifications(page);
        expect(items.every((item) => item.userAccountId === accountId)).toBe(
          true,
        );
        return expectations.every(
          ({ kind, resourceId, minimum }) =>
            items.filter(
              (item) => item.kind === kind && item.resourceId === resourceId,
            ).length >= minimum,
        );
      },
      {
        timeout: 90_000,
        intervals: [2_000],
        message: "Expected scoped background notifications were not delivered",
      },
    )
    .toBe(true);
}

async function replay(page: Page, response: Response) {
  const path = new URL(response.url()).pathname;
  const body = response.request().postData();
  return page.evaluate(
    async ({ path, body }) => {
      const csrf = await fetch("/api/v1/auth/csrf", { cache: "no-store" });
      if (!csrf.ok) throw new Error(`CSRF refresh returned ${csrf.status}.`);
      const { token } = await csrf.json();
      const result = await fetch(path, {
        method: "POST",
        headers: { "Content-Type": "application/json", "X-CSRF-TOKEN": token },
        body,
      });
      if (result.status !== 200)
        throw new Error(
          `Idempotent replay for ${path} returned ${result.status}.`,
        );
      return result.json();
    },
    { path, body },
  );
}

test("SEC-13: residents can read their own contact details", async ({
  browser,
}, testInfo) => {
  const { page } = await signIn(browser, fixture(), "ana", "Resident");
  try {
    const contact = page.waitForResponse(
      (response) =>
        new URL(response.url()).pathname === "/api/v1/me/profile" &&
        response.request().method() === "GET",
    );
    await page.goto(`/dashboard?buildingId=${building}`);
    const response = await contact;
    expect(
      new URL(response.url()).searchParams.get("expectedAccountId"),
    ).toMatch(/^[\da-f-]{36}$/i);
    expect(response.status()).toBe(200);
    expect(await response.headerValue("cache-control")).toContain("no-store");
    const widget = page.getByRole("region", { name: "My profile & access" });
    await expect(widget.getByText("Ana", { exact: true })).toBeVisible();
    await expect(
      widget.getByText(
        "person-530000000000000000000000000007f0@example.invalid",
        { exact: true },
      ),
    ).toBeVisible();
    await expect(widget.getByText("+1 202-555-0100")).toBeVisible();
    await expect(widget.getByText(/Resident · Aurora/)).toBeVisible();
    await expectPageFits(page, phone.width, "Resident contact details");
    await widget.screenshot({
      path: testInfo.outputPath("sec-13-resident-profile.png"),
    });

    const simulatedFailure = Promise.withResolvers<void>();
    await page.route(
      (url) => url.pathname === "/api/v1/me/profile",
      async (route) => {
        await simulatedFailure.promise;
        await route.fulfill({
          status: 503,
          contentType: "application/problem+json",
          json: { title: "Contact details temporarily unavailable." },
        });
      },
      { times: 1 },
    );
    const refresh = page.getByRole("button", { name: "Refresh dashboard" });
    try {
      await refresh.click();
      await expect(widget.getByRole("status")).toHaveText(
        "Loading your contact details...",
      );
      await widget.screenshot({
        path: testInfo.outputPath("sec-13-resident-profile-loading.png"),
      });
    } finally {
      simulatedFailure.resolve();
    }
    await expect(widget.getByRole("alert")).toHaveText(
      "Contact details temporarily unavailable.",
    );
    await expect(widget.getByText(/Resident · Aurora/)).toBeVisible();
    await widget.screenshot({
      path: testInfo.outputPath("sec-13-resident-profile-error.png"),
    });
    await refresh.click();
    await expect(widget.getByText("+1 202-555-0100")).toBeVisible();
  } finally {
    await page.close();
  }
});

test("Scenario A: Aurora 4B leak from resident report to closure", async ({
  browser,
}, evidence) => {
  const settings = fixture();
  const resident = await signIn(browser, settings, "ana", "Resident");
  const manager = await signIn(browser, settings, "mihai", "BuildingManager");
  const technician = await signIn(browser, settings, "ioana", "Technician");
  const administrator = await signIn(
    browser,
    settings,
    "radu",
    "Administrator",
  );
  try {
    const title = `Signature leak 4B ${randomUUID()}`;
    const { page } = resident;
    await openBuildingPage(administrator.page, "/properties");
    await expect(
      administrator.page.getByRole("region", { name: "Property inventory" }),
    ).toBeVisible();
    const admin = administrator.page;
    await openBuildingPage(admin, "/administration");
    const addContact = admin.getByRole("button", { name: "Add a contact" });
    const contact = admin.getByRole("dialog", { name: "Add a contact" });
    for (const [device, viewport] of staffViewports) {
      await admin.setViewportSize(viewport);
      await expect(addContact).toBeVisible();
      await expectPageFits(
        admin,
        viewport.width,
        `Administrator directory on ${device}`,
      );
      await addContact.click();
      await expect(
        contact.getByRole("textbox", { name: "Display name" }),
      ).toBeVisible();
      await expect(
        contact.getByRole("button", { name: "Create contact" }),
      ).toBeInViewport({ ratio: 1 });
      await admin.screenshot({
        path: evidence.outputPath(`administrator-${device}.png`),
      });
      await contact
        .getByRole("button", { name: "Cancel contact creation" })
        .click();
      await expect(addContact).toBeFocused();
    }
    await openBuildingPage(page, "/work-orders");
    const form = page.getByRole("form", { name: "Report a repair" });
    await form.getByLabel("Unit or shared space").selectOption({ label: "4B" });
    await expect(form.getByLabel("Unit or shared space")).toHaveValue(unit);
    await form.getByLabel("Short title").fill(title);
    await form
      .getByLabel("What needs repair?")
      .fill("Synthetic kitchen pipe leak in Aurora 4B.");
    await expectPageFits(page, phone.width, "Resident repair form");
    const created = await write(
      page,
      "POST",
      "work-orders",
      () => form.getByRole("button", { name: "Submit repair" }).tap(),
      201,
    );
    const { id } = await created.json();
    const detail = `work-orders/${id}`;
    await expect(page.getByRole("link", { name: title })).toBeVisible();
    await page.getByRole("link", { name: title }).click();
    await expect(page.getByRole("heading", { name: title })).toBeVisible();

    const upload = page.getByRole("form", { name: "Attach a repair image" });
    await upload.getByLabel("PNG or JPEG, maximum 2 MiB").setInputFiles({
      name: "synthetic-leak.png",
      mimeType: "image/png",
      buffer: photo,
    });
    await write(page, "POST", `${detail}/attachments`, submit(upload), 201);
    const download = page.waitForEvent("download");
    await page.getByRole("button", { name: "Download PNG image" }).click();
    expect(await readFile(await (await download).path())).toEqual(photo);

    await openBuildingPage(page, "/map");
    const map = await readJson<{
      floors: { id: string; name: string; number: number }[];
      units: { id: string; floorId: string }[];
      openWorkOrderUnitIds: string[];
    }>(page, `buildings/${building}/map`);
    const floor = map.floors.find((f) => f.number === 4);
    expect(floor).toBeDefined();
    expect(map.units).toContainEqual(
      expect.objectContaining({ id: unit, floorId: floor?.id }),
    );
    expect(map.openWorkOrderUnitIds).toContain(unit);
    await page
      .getByRole("combobox", { name: "Floor", exact: true })
      .selectOption(floor!.id);
    const floorMap = page.getByRole("group", {
      name: `${floor?.name} unit layout`,
    });
    await expect(floorMap.getByText("4B", { exact: true })).toBeVisible();
    await expectPageFits(page, phone.width, "Resident floor map");

    const staff = manager.page;
    await openBuildingPage(staff, `/${detail}`);
    await staff.getByLabel("Repair status").selectOption("Triaged");
    await transition(staff, id, "Update status", "Triaged");
    const priority = staff.getByRole("form", { name: "Change priority" });
    await priority.getByLabel("Priority").selectOption("High");
    await write(
      staff,
      "PUT",
      `${detail}/priority`,
      submit(priority, "Change priority"),
      200,
    );
    await expect(
      staff.getByText("High priority", { exact: true }),
    ).toBeVisible();
    const assignment = staff.getByRole("form", { name: "Assign technician" });
    await assignment
      .getByLabel("Building technician")
      .selectOption(technician.id);
    await write(
      staff,
      "PUT",
      `${detail}/assignment`,
      submit(assignment, "Assign technician"),
      200,
    );
    await expect(
      staff.getByText("Status: Assigned", { exact: true }),
    ).toBeVisible();

    const tech = technician.page;
    await openBuildingPage(tech, "/dashboard");
    const queue = tech.getByRole("region", {
      name: "Assigned work",
      exact: true,
    });
    await queue.getByRole("button", { name: /^Open \(/ }).tap();
    await queue.getByLabel("Search my queue").fill(title);
    const assigned = queue.getByRole("link", { name: title, exact: true });
    await expect(assigned).toBeVisible();
    await expectPageFits(tech, phone.width, "Technician queue");
    const action = queue.getByRole("button", { name: "Start work" });
    await action.scrollIntoViewIfNeeded();
    await expect(action).toBeInViewport({ ratio: 1 });
    await tech.screenshot({
      path: evidence.outputPath("technician-phone.png"),
    });
    await write(tech, "POST", `${detail}/transitions`, () => action.tap(), 200);
    await assigned.tap();
    await expect(
      tech.getByText("Status: In progress", { exact: true }),
    ).toBeVisible();
    const note = tech.getByRole("form", { name: "Add private staff note" });
    await note
      .getByLabel("Private note")
      .fill("Synthetic staff-only inspection.");
    await write(tech, "POST", `${detail}/internal-notes`, submit(note), 201);
    await expect(
      tech.getByText("Synthetic staff-only inspection.", { exact: true }),
    ).toBeVisible();
    const comment = tech.getByRole("form", { name: "Add public comment" });
    await comment
      .getByLabel("Comment (visible to the resident)")
      .fill("Synthetic repair completed; please confirm.");
    await write(tech, "POST", `${detail}/comments`, submit(comment), 201);
    await transition(tech, id, "Resolve repair", "Resolved");

    await openBuildingPage(page, `/${detail}`);
    await expect(
      page.getByText("Synthetic repair completed; please confirm.", {
        exact: true,
      }),
    ).toBeVisible();
    await expect(
      page.getByRole("heading", { name: "Private staff notes" }),
    ).toHaveCount(0);
    expect(
      await page.evaluate(
        async (path) => (await fetch(path)).status,
        `/api/v1/${detail}/internal-notes`,
      ),
    ).toBe(403);
    await transition(page, id, "Confirm and close", "Closed");
    await expectPageFits(page, phone.width, "Resident repair detail");
    const saved = await readJson<{
      history: unknown[];
      attachments: unknown[];
    }>(page, detail);
    expect(saved.history.length).toBeGreaterThanOrEqual(6);
    expect(saved.attachments).toHaveLength(1);
    expect(JSON.stringify(saved)).not.toContain(
      "Synthetic staff-only inspection.",
    );
    await page.screenshot({
      path: evidence.outputPath("scenario-a-closed.png"),
    });
    await expectNotifications(staff, manager.id, [
      { kind: "work_order.submitted", resourceId: id, minimum: 1 },
    ]);
    await expectNotifications(tech, technician.id, [
      { kind: "work_order.assigned", resourceId: id, minimum: 1 },
    ]);
    await expectNotifications(page, resident.id, [
      { kind: "work_order.updated", resourceId: id, minimum: 5 },
    ]);
  } finally {
    await Promise.all(
      [resident, manager, technician, administrator].map(({ page }) =>
        page.close(),
      ),
    );
  }
});

test("Scenario B: Aurora month-end statements and simulated payment", async ({
  browser,
}, evidence) => {
  const settings = fixture();
  const manager = await signIn(browser, settings, "mihai", "BuildingManager");
  const resident = await signIn(browser, settings, "ana", "Resident");
  try {
    const { page } = manager;
    const year = settings.reference.getUTCFullYear();
    const month = settings.reference.getUTCMonth();
    const day = (offset: number, date: number) =>
      new Date(Date.UTC(year, month + offset, date)).toISOString().slice(0, 10);
    await openBuildingPage(page, "/billing");
    await page.getByRole("button", { name: "Issue billing period" }).click();
    const preview = page.getByRole("form", {
      name: "Calculate billing preview",
    });
    await preview.getByLabel("Period starts", { exact: true }).fill(day(-1, 1));
    await preview.getByLabel("Period ends (exclusive)").fill(day(0, 1));
    await preview.getByLabel("Payment due date").fill(day(0, 15));
    await preview.getByLabel("Shared costs").fill("300");
    await preview.getByLabel("Shared allocation").selectOption("Equal");
    const calculated = await write(
      page,
      "POST",
      "billing-runs/preview",
      submit(preview, "Preview charges"),
      200,
    );
    const rows: { total: number; lines: { amount: number }[] }[] =
      await calculated.json();
    expect(rows).toHaveLength(30);
    for (const row of rows) {
      expect(
        row.lines.reduce((sum, line) => sum + Math.round(line.amount * 100), 0),
      ).toBe(Math.round(row.total * 100));
    }
    await expect(
      page.getByRole("heading", { name: "Preview (not yet issued)" }),
    ).toBeVisible();
    const apartmentPreview = page
      .locator("summary")
      .filter({ hasText: /^Unit 4B · / });
    await expect(apartmentPreview).toBeVisible();
    await apartmentPreview.locator("..").screenshot({
      path: evidence.outputPath("scenario-b-preview.png"),
    });
    const issue = page.getByRole("button", {
      name: "Confirm and issue statements",
    });
    for (const [device, viewport] of staffViewports) {
      await page.setViewportSize(viewport);
      await expectPageFits(
        page,
        viewport.width,
        `Manager billing on ${device}`,
      );
      await issue.scrollIntoViewIfNeeded();
      await expect(issue).toBeInViewport({ ratio: 1 });
      await page.screenshot({
        path: evidence.outputPath(`manager-${device}.png`),
      });
    }
    page.once("dialog", (dialog) => dialog.accept());
    const issued = await write(
      page,
      "POST",
      "billing-runs",
      () => issue.press("Enter"),
      201,
    );
    await expect(
      page
        .getByRole("dialog")
        .getByRole("button", { name: "Statements issued" }),
    ).toBeDisabled();
    const run = await issued.json();
    expect(await replay(page, issued)).toMatchObject({
      id: run.id,
      replayed: true,
    });

    const tenant = resident.page;
    await openBuildingPage(tenant, "/billing");
    const result = await readJson<{
      items: {
        id: string;
        billingRunId: string;
        unitId: string;
        total: number;
      }[];
    }>(tenant, `statements?buildingId=${building}&page=1&pageSize=25`);
    const matching = result.items.filter(
      (statement) => statement.billingRunId === run.id,
    );
    expect(matching).toHaveLength(1);
    const [statement] = matching;
    expect(statement.unitId).toBe(unit);
    const table = tenant.getByRole("table").filter({
      has: tenant.getByRole("columnheader", {
        name: "Adjusted statement total",
      }),
    });
    const row = table.getByRole("row").nth(result.items.indexOf(statement) + 1);
    await expect(
      row.getByRole("cell", { name: "4B", exact: true }),
    ).toBeVisible();
    const view = row.getByRole("button", { name: "View statement" });
    await write(
      tenant,
      "GET",
      `statements/${statement.id}`,
      () => view.press("Enter"),
      200,
    );
    const payment = tenant.getByRole("form", {
      name: "Record simulated payment",
    });
    await expect(payment.getByLabel("Amount (simulation only)")).toHaveValue(
      statement.total.toFixed(2),
    );
    const paid = await write(
      tenant,
      "POST",
      `statements/${statement.id}/simulated-payments`,
      submit(payment, "Simulate payment"),
      201,
    );
    await expect(
      tenant.getByRole("button", { name: "Refresh statement balance" }),
    ).toBeVisible();
    await expect(payment).toHaveCount(0);
    expect(await replay(tenant, paid)).toMatchObject({
      id: (await paid.json()).id,
      replayed: true,
    });
    expect(
      (await readJson<{ paid: number }>(tenant, `statements/${statement.id}`))
        .paid,
    ).toBe(statement.total);
    const details = tenant
      .getByRole("heading", { name: "Statement details" })
      .locator("..");
    await expect(
      details
        .getByText("Outstanding", { exact: true })
        .locator("xpath=following-sibling::dd[1]"),
    ).toHaveText("0.00");
    await expectPageFits(tenant, phone.width, "Resident paid statement");
    await details.screenshot({
      path: evidence.outputPath("scenario-b-paid.png"),
    });
    await expectNotifications(tenant, resident.id, [
      { kind: "statement.issued", resourceId: statement.id, minimum: 1 },
      { kind: "payment.recorded", resourceId: statement.id, minimum: 1 },
    ]);
  } finally {
    await Promise.all([manager, resident].map(({ page }) => page.close()));
  }
});

test("M3: lease lifecycle preserves renewal, cancellation, and scheduled ending", async ({
  browser,
}, evidence) => {
  const settings = fixture();
  const manager = await signIn(browser, settings, "mihai", "BuildingManager");
  const resident = await signIn(browser, settings, "ana", "Resident");
  try {
    const { page } = manager;
    await openBuildingPage(page, "/residents");
    const form = page.getByRole("form", {
      name: "Draft a lease for an existing household",
    });
    const leases = await readJson<{
      items: {
        id: string;
        unitId: string;
        householdId: string;
        householdName: string;
        from: string;
        until: string;
      }[];
    }>(page, `buildings/${building}/leases?pageSize=100`);
    const seed = leases.items.find((lease) => lease.unitId === unit);
    if (!seed) throw new Error("Aurora 4B is missing its seeded lease.");
    const { householdId, householdName } = seed;

    const from = new Date(settings.reference);
    from.setUTCFullYear(from.getUTCFullYear() + 3);
    const until = new Date(from);
    until.setUTCMonth(until.getUTCMonth() + 1);
    const start = from.toISOString().slice(0, 10);
    const end = until.toISOString().slice(0, 10);
    const root = `buildings/${building}/lease-drafts`;
    const drafts = page.getByRole("region", { name: "Lease drafts" });
    const existing = page.getByRole("region", { name: "Existing leases" });
    const effective = existing.getByRole("row").filter({ hasText: start });

    const sourceRow = existing.getByRole("row").filter({
      has: page.getByRole("cell", { name: "4B", exact: true }),
    });
    const boundary = new Date();
    boundary.setUTCDate(boundary.getUTCDate() + 7);
    const effectiveOn = boundary.toISOString().slice(0, 10);
    await sourceRow
      .getByText("Terminate lease early", { exact: true })
      .press("Enter");
    const termination = sourceRow.getByRole("form", {
      name: `Terminate lease for ${householdName}`,
    });
    await termination
      .getByLabel("Termination effective date")
      .fill(effectiveOn);
    await termination
      .getByLabel("Termination reason")
      .fill("Synthetic early move-out agreement");
    await write(
      page,
      "POST",
      `leases/${seed.id}/terminate`,
      submit(termination, "Terminate lease"),
      200,
    );
    const leaseFeedback = existing.getByRole("group", {
      name: "Lease action result",
    });
    await expect(leaseFeedback).toContainText("Termination recorded");
    await expect(leaseFeedback).toBeFocused();
    await expect(
      sourceRow.getByText("Termination scheduled", { exact: false }),
    ).toBeVisible();
    await expect(
      sourceRow.getByText(`Original end: ${seed.until}`),
    ).toBeVisible();

    async function saveDraft(rent: string, draftStart = start, draftEnd = end) {
      await form.getByLabel("Residential unit").selectOption(unit);
      await form.getByLabel("Household to lease to").selectOption(householdId);
      await form.getByLabel("Lease start").fill(draftStart);
      await form.getByLabel("Lease end (exclusive)").fill(draftEnd);
      await form.getByLabel("Monthly rent").fill(rent);
      await form.getByLabel("Currency code").fill("EUR");
      const response = await write(
        page,
        "POST",
        root,
        submit(form, "Save draft"),
        201,
      );
      const draft: { id: string } = await response.json();
      return {
        id: draft.id,
        rent,
        row: drafts.getByRole("row").filter({ hasText: rent }),
      };
    }

    await sourceRow
      .getByText("Draft renewal for unit 4B", { exact: true })
      .press("Enter");
    const renewal = sourceRow.getByRole("form", {
      name: `Draft renewal for ${householdName}, unit 4B, lease ending ${effectiveOn}`,
    });
    await expect(renewal.getByLabel("Renewal start")).toHaveValue(effectiveOn);
    await renewal.getByLabel("Renewal start").fill(start);
    await renewal.getByLabel("Renewal end (exclusive)").fill(end);
    await renewal.getByLabel("Renewal monthly rent").fill("731.0049");
    await renewal.getByLabel("Currency code").fill("EUR");
    await renewal.getByLabel("Agreed deposit (optional)").fill("250.125");
    await renewal
      .getByLabel("Manager notes (optional)")
      .fill("Synthetic key handover note.");
    const renewed = await write(
      page,
      "POST",
      `buildings/${building}/leases/${seed.id}/renewal-drafts`,
      submit(renewal, "Save renewal draft"),
      201,
    );
    await expect(leaseFeedback).toContainText(
      "Renewal draft saved for unit 4B.",
    );
    await expect(leaseFeedback).toBeFocused();
    const linked: { id: string; previousLeaseId: string } =
      await renewed.json();
    expect(linked.previousLeaseId).toBe(seed.id);
    const first = {
      id: linked.id,
      rent: "731.0049",
      row: drafts.getByRole("row").filter({ hasText: "731.0049" }),
    };
    const second = await saveDraft("742.1235");
    await expect(first.row).toBeVisible();
    await expect(second.row).toBeVisible();
    await expect(effective).toHaveCount(0);
    await page.reload();
    await expect(first.row).toBeVisible();
    await expect(second.row).toBeVisible();
    await drafts.screenshot({
      path: evidence.outputPath("m3-drafts-saved.png"),
    });

    async function activate(
      draft: typeof first,
      status: number,
      draftStart = start,
      draftEnd = end,
    ) {
      await draft.row.getByText("Review draft for unit 4B").press("Enter");
      const review = draft.row.getByRole("form", {
        name: `Activate lease for ${householdName}, unit 4B, ${draftStart} to ${draftEnd}, monthly rent EUR ${draft.rent}`,
      });
      return write(
        page,
        "POST",
        `${root}/${draft.id}/activate`,
        submit(review, "Activate lease"),
        status,
      );
    }

    const activation = await activate(first, 201);
    expect(activation.headers().location).toBe(`/api/v1/leases/${first.id}`);
    expect(await activation.json()).toMatchObject({
      currency: "EUR",
      deposit: 250.125,
      previousLeaseId: seed.id,
    });
    await expect(
      drafts
        .getByRole("status")
        .filter({ hasText: "Lease activated for unit 4B." }),
    ).toBeVisible();
    await expect(
      drafts.getByRole("group", {
        name: `Activation result for ${householdName}, unit 4B, ${start} to ${end}, monthly rent EUR ${first.rent}`,
      }),
    ).toBeFocused();
    await expect(first.row).toHaveCount(0);
    await expect(effective).toHaveCount(1);
    await expect(effective).toContainText("EUR 731.0049");
    await expect(
      effective.getByText("Linked renewal", { exact: true }),
    ).toBeVisible();
    await expect(effective).toContainText("Deposit: EUR 250.125");
    await effective.getByText("Manager notes", { exact: true }).press("Enter");
    await expect(
      effective.getByText("Synthetic key handover note."),
    ).toBeVisible();
    await effective.screenshot({
      path: evidence.outputPath("m3-lease-terms.png"),
    });
    await effective.getByText("Change lease", { exact: true }).press("Enter");
    const rentInput = effective.getByLabel("Updated monthly rent");
    await expect(rentInput).toHaveValue("731.0049");
    expect(
      await rentInput.evaluate((input: HTMLInputElement) =>
        input.checkValidity(),
      ),
    ).toBe(true);

    const conflict = await activate(second, 409);
    expect(await conflict.json()).toMatchObject({ title: "lease_overlap" });
    await expect(
      drafts.getByText("The requested lease overlaps an existing lease."),
    ).toBeVisible();
    await expect(drafts.getByText("Lease activated for unit 4B.")).toHaveCount(
      0,
    );
    await expect(effective).toHaveCount(1);
    await drafts.screenshot({
      path: evidence.outputPath("m3-activation-conflict.png"),
    });
    await page.reload();
    await expect(second.row).toBeVisible();
    await expect(first.row).toHaveCount(0);
    await expect(effective).toHaveCount(1);

    await second.row.getByText("Review draft for unit 4B").press("Enter");
    const cancellation = second.row.getByRole("form", {
      name: `Cancel draft for ${householdName}, unit 4B, ${start} to ${end}, monthly rent EUR ${second.rent}`,
    });
    await write(
      page,
      "POST",
      `${root}/${second.id}/cancel`,
      submit(cancellation, "Cancel draft"),
      204,
    );
    await expect(
      drafts.getByText("Draft cancelled for unit 4B."),
    ).toBeVisible();
    await page.reload();
    await expect(
      second.row.getByText("Cancelled", { exact: true }),
    ).toBeVisible();
    await expect(second.row.getByText("Review draft for unit 4B")).toHaveCount(
      0,
    );
    await expect(effective).toHaveCount(1);
    await drafts.screenshot({
      path: evidence.outputPath("m3-renewal-competing-draft-cancelled.png"),
    });

    const historicStart = new Date(`${seed.from}T00:00:00Z`);
    historicStart.setUTCDate(historicStart.getUTCDate() - 7);
    const historicDate = historicStart.toISOString().slice(0, 10);
    const historic = await saveDraft("700.0001", historicDate, seed.from);
    await activate(historic, 201, historicDate, seed.from);
    await expect
      .poll(
        async () => {
          const history = await readJson<{
            items: { id: string; endedAt: string | null }[];
          }>(page, `buildings/${building}/leases?pageSize=100`);
          return history.items.some(
            (lease) => lease.id === historic.id && lease.endedAt !== null,
          );
        },
        { timeout: 65_000, intervals: [2_000, 5_000] },
      )
      .toBe(true);
    await page.reload();
    await existing.getByRole("button", { name: "Next", exact: true }).click();
    const ended = existing.getByRole("row").filter({ hasText: historicDate });
    const status = ended.getByRole("cell").filter({ hasText: /^Ended/ });
    await expect(status).toBeVisible();
    await expect(ended.getByText("Change lease")).toHaveCount(0);
    await expect(ended.getByText("Draft renewal for unit 4B")).toBeVisible();
    await status.screenshot({
      path: evidence.outputPath("m3-scheduled-ended.png"),
    });

    await openBuildingPage(resident.page, "/residents");
    await expect(
      resident.page.getByRole("heading", { name: "Residents & leases" }),
    ).toBeVisible();
    await expect(
      resident.page.getByRole("region", { name: "Lease drafts" }),
    ).toHaveCount(0);
  } finally {
    await Promise.all([manager, resident].map(({ page }) => page.close()));
  }
});

test("M3-06: expiry reminder opens the exact lease in another building", async ({
  browser,
}, evidence) => {
  const settings = fixture();
  const cedar = "53000000-0000-0000-0000-000000000002";
  const admin = await signIn(browser, settings, "radu", "Administrator");
  const manager = await signIn(browser, settings, "mihai", "BuildingManager");
  const resident = await signIn(browser, settings, "ana", "Resident");
  try {
    async function setupPost(
      page: Page,
      path: string,
      data: object,
      status: number,
    ) {
      const { token } = await readJson<{ token: string }>(page, "auth/csrf");
      const response = await page.request.post(`/api/v1/${path}`, {
        data,
        headers: { "X-CSRF-TOKEN": token },
      });
      expect(response.status(), `POST ${path}`).toBe(status);
    }

    await setupPost(
      admin.page,
      `accounts/${resident.id}/roles`,
      { role: "Resident", buildingId: cedar },
      201,
    );
    const { personId } = await readJson<{ personId: string }>(
      resident.page,
      "me",
    );
    const leases = await readJson<{
      items: {
        id: string;
        householdId: string;
        unitNumber: string;
        from: string;
        version: string;
      }[];
    }>(manager.page, `buildings/${cedar}/leases?pageSize=100`);
    const lease = leases.items.find(({ unitNumber }) => unitNumber === "1A");
    if (!lease) throw new Error("Cedar 1A is missing its seeded lease.");
    await setupPost(
      manager.page,
      `households/${lease.householdId}/members`,
      { personId, from: lease.from },
      201,
    );
    const boundary = new Date();
    boundary.setUTCDate(boundary.getUTCDate() + 7);
    const effectiveOn = boundary.toISOString().slice(0, 10);
    await setupPost(
      manager.page,
      `leases/${lease.id}/terminate`,
      {
        effectiveOn,
        reason: "Synthetic Cedar move-out",
        version: lease.version,
      },
      200,
    );
    await Promise.all(
      [manager, resident].map(({ page, id }) =>
        expectNotifications(page, id, [
          { kind: "lease.expiring", resourceId: lease.id, minimum: 1 },
        ]),
      ),
    );
    const [managerNotices, residentNotices] = await Promise.all(
      [manager, resident].map(async ({ page }) =>
        (await readNotifications(page)).filter(
          (n) => n.kind === "lease.expiring" && n.resourceId === lease.id,
        ),
      ),
    );
    expect(managerNotices).toHaveLength(1);
    expect(residentNotices).toHaveLength(1);

    const { page } = resident;
    await openBuildingPage(page, "/notifications");
    await expect(
      page.getByRole("option", { name: "Cedar Residence" }),
    ).toHaveCount(1);
    const reminder = page
      .getByRole("article")
      .filter({
        has: page.getByRole("heading", { name: "lease expiring", exact: true }),
      })
      .filter({ hasText: lease.id });
    await expect(reminder).toHaveCount(1);
    await reminder.screenshot({
      path: evidence.outputPath("m3-06-tenant-expiry-reminder.png"),
    });
    await write(
      page,
      "POST",
      `notifications/${residentNotices[0].id}/read`,
      () =>
        reminder
          .getByRole("button", { name: "Mark as read", exact: true })
          .click(),
      204,
    );
    await expect(
      reminder.getByRole("button", { name: "Mark as unread", exact: true }),
    ).toBeVisible();
    await reminder.getByRole("link", { name: "View lease" }).click();
    await expect(page).toHaveURL(
      `${settings.origin}/residents?leaseId=${lease.id}`,
    );
    await expect(
      page.getByRole("heading", { name: "Lease for unit 1A" }),
    ).toBeVisible();
    await expect(
      page.getByRole("combobox", { name: "Selected building" }),
    ).toHaveValue(cedar);
    await expect(page.getByText("Building: Cedar Residence")).toBeVisible();
    await expect(page.getByText(effectiveOn, { exact: true })).toBeVisible();
    await page
      .getByRole("main")
      .screenshot({ path: evidence.outputPath("m3-06-scoped-lease.png") });
    await page
      .getByRole("link", { name: "View all leases in this building" })
      .click();
    await expect(page).toHaveURL(
      `${settings.origin}/residents?buildingId=${cedar}`,
    );
    await expect(
      page.getByRole("combobox", { name: "Selected building" }),
    ).toHaveValue(cedar);
    const unitHistory = page.getByRole("combobox", {
      name: "View history for unit",
    });
    await unitHistory.selectOption({ label: "1A" });
    await expect(
      page.getByRole("row").filter({ hasText: effectiveOn }),
    ).toBeVisible();
  } finally {
    await Promise.all(
      [admin, manager, resident].map(({ page }) => page.close()),
    );
  }
});
