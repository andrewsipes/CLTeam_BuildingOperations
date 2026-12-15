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

async function expectNotifications(
  page: Page,
  accountId: string,
  expectations: { kind: string; resourceId: string; minimum: number }[],
) {
  await expect
    .poll(
      async () => {
        const items: {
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
    const floorImage = page.getByRole("img", {
      name: `${floor?.name} unit layout`,
    });
    await expect(floorImage.getByText("4B", { exact: true })).toBeVisible();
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
    const apartmentPreview = page.getByRole("heading", { name: /^Unit 4B · / });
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
      page.getByRole("button", { name: "Statements issued" }),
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
      has: tenant.getByRole("columnheader", { name: "Statement total" }),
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

test("M3: a manager activates one of two overlapping lease drafts", async ({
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
      items: { unitId: string; householdId: string; householdName: string }[];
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

    async function saveDraft(rent: string) {
      await form.getByLabel("Residential unit").selectOption(unit);
      await form.getByLabel("Household to lease to").selectOption(householdId);
      await form.getByLabel("Lease start").fill(start);
      await form.getByLabel("Lease end (exclusive)").fill(end);
      await form.getByLabel("Monthly rent").fill(rent);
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

    const first = await saveDraft("731.0049");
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

    async function activate(draft: typeof first, status: number) {
      await draft.row.getByText("Review draft for unit 4B").press("Enter");
      const review = draft.row.getByRole("form", {
        name: `Activate lease for ${householdName}, unit 4B, ${start} to ${end}, monthly rent ${draft.rent}`,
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
    await expect(
      drafts
        .getByRole("status")
        .filter({ hasText: "Lease activated for unit 4B." }),
    ).toBeVisible();
    await expect(
      drafts.getByRole("group", {
        name: `Activation result for ${householdName}, unit 4B, ${start} to ${end}, monthly rent ${first.rent}`,
      }),
    ).toBeFocused();
    await expect(first.row).toHaveCount(0);
    await expect(effective).toHaveCount(1);
    await expect(effective).toContainText("731.00");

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
