import { expect, test, type Page } from "@playwright/test";
import type { BuildingMap } from "../src/types";
import { validationMessages } from "../src/generated/validation-messages";

test.use({ channel: process.env.PX02_BROWSER_CHANNEL });

const building = "53000000-0000-0000-0000-000000000001";
const map: BuildingMap = {
  floors: [{ id: "floor", name: "Synthetic floor", number: 1, version: "v1" }],
  units: [
    {
      id: "unit",
      buildingId: building,
      floorId: "floor",
      number: "101",
      type: "Apartment",
      rooms: 2,
      area: 60,
      x: 0,
      y: 0,
      width: 90,
      height: 80,
      isCommonSpace: false,
      version: "v1",
    },
  ],
  occupiedUnitIds: [],
  openWorkOrderUnitIds: [],
  unitStatuses: [
    { unitId: "unit", occupancy: "Vacant", operationalState: "Normal" },
  ],
};
const emptyMap: BuildingMap = {
  ...map,
  floors: [],
  units: [],
  unitStatuses: [],
};

test("PX-03 shared form validation preserves correction and pending behavior", async ({
  page,
}, testInfo) => {
  const data = await fixture(page, "/unused", {}, {});
  data.setState("populated");
  await page.route("**/api/v1/auth/csrf", (route) =>
    route.fulfill({ json: { token: "px03-synthetic-csrf" } }),
  );
  let writes = 0;
  const pending = Promise.withResolvers<void>();
  await page.route(`**/api/v1/buildings/${building}/people`, async (route) => {
    if (route.request().method() !== "POST") return route.fallback();
    writes++;
    expect(route.request().postDataJSON()).toEqual({
      displayName: "Synthetic PX-03 contact",
      email: "synthetic@example.invalid",
      phone: "+12025550100",
    });
    if (writes === 1)
      return route.fulfill({
        status: 400,
        contentType: "application/problem+json",
        headers: { "X-Correlation-ID": "px03-synthetic" },
        json: {
          title: "One or more validation errors occurred.",
          status: 400,
          traceId: "px03-synthetic",
          errors: { Email: [validationMessages.email] },
        },
      });
    await pending.promise;
    return route.fulfill({ status: 201, json: { id: "synthetic-person" } });
  });
  try {
    await page.goto(`${data.origin}/residents?buildingId=${building}`);
    const form = page.getByRole("form", { name: "Create building person" });
    const name = form.getByLabel("New person's display name");
    const email = form.getByLabel("Email", { exact: true });
    const phone = form.getByLabel("Phone", { exact: true });
    const save = form.getByRole("button", { name: "Save", exact: true });
    await name.fill(" ");
    await save.click();
    await expect(name).toBeFocused();
    await expect(name).toHaveAccessibleDescription(validationMessages.required);
    expect(writes).toBe(0);
    await name.fill("Synthetic PX-03 contact");
    await email.fill("invalid");
    await phone.fill("+12025550100");
    await save.click();
    await expect(email).toBeFocused();
    await expect(email).toHaveAccessibleDescription(validationMessages.email);
    expect(writes).toBe(0);
    await email.fill("synthetic@example.invalid");
    await save.click();
    await expect(form.getByRole("alert")).toContainText(
      validationMessages.email,
    );
    await expect(email).toBeFocused();
    await expect(name).toHaveValue("Synthetic PX-03 contact");
    await expect(email).toHaveValue("synthetic@example.invalid");
    await form.screenshot({
      path: testInfo.outputPath("px-03-inline-error.png"),
    });
    expect(writes).toBe(1);
    await save.click();
    await expect(
      form.getByRole("button", { name: "Working..." }),
    ).toBeDisabled();
    await form.evaluate((element) =>
      element.dispatchEvent(
        new Event("submit", { bubbles: true, cancelable: true }),
      ),
    );
    expect(writes).toBe(2);
    pending.resolve();
    await expect(form.getByRole("status")).toHaveText(
      "Completed successfully.",
    );
    await form.screenshot({ path: testInfo.outputPath("px-03-corrected.png") });
    expect(writes).toBe(2);
  } finally {
    pending.resolve();
  }
});

async function fixture(
  page: Page,
  resource: string,
  populated: unknown,
  empty: unknown,
) {
  const base = process.env.PX02_BASE_URL ?? process.env.SIGNATURE_BASE_URL;
  if (!base)
    throw new Error(
      "Set PX02_BASE_URL or SIGNATURE_BASE_URL to a local frontend.",
    );
  const origin = new URL(base);
  if (origin.protocol !== "http:" || origin.hostname !== "localhost")
    throw new Error(
      "Synthetic view-state checks require an HTTP localhost origin.",
    );
  let state: "loading" | "error" | "empty" | "populated" = "loading";
  let release: () => void = () => {};
  const pending = new Promise<void>((resolve) => {
    release = resolve;
  });
  await page.route("**/config.json", (route) =>
    route.fulfill({ json: { mode: "Local" } }),
  );
  await page.route("**/api/v1/**", async (route) => {
    const url = new URL(route.request().url());
    const path = url.pathname.slice("/api/v1".length);
    if (path === "/auth/session")
      return route.fulfill({
        json: { signedIn: true, name: "Synthetic manager" },
      });
    if (path === "/me")
      return route.fulfill({
        json: {
          id: "manager",
          personId: "manager-person",
          localAccountsEnabled: true,
          roles: [
            { id: "grant", role: "BuildingManager", buildingId: building },
          ],
        },
      });
    if (path === "/buildings")
      return route.fulfill({
        json: {
          items: [
            {
              id: building,
              name: "Synthetic building",
              address: "Example Lane",
              version: "v1",
            },
          ],
          total: 1,
          page: 1,
          pageSize: 100,
        },
      });
    if (path === "/notifications/unread-count")
      return route.fulfill({ json: { count: 0 } });
    if (path === resource) {
      if (state === "loading") await pending;
      if (state === "error")
        return route.fulfill({
          status: 503,
          json: {
            title: "Service unavailable",
            status: 503,
            detail: "Synthetic dataset temporarily unavailable.",
            traceId: "px02-synthetic",
          },
        });
      return route.fulfill({ json: state === "empty" ? empty : populated });
    }
    if (path.endsWith("/map")) return route.fulfill({ json: map });
    if (
      [
        "people",
        "residents",
        "households",
        "leases",
        "lease-drafts",
        "units",
      ].some((name) => path === `/buildings/${building}/${name}`)
    )
      return route.fulfill({
        json: { items: [], total: 0, page: 1, pageSize: 25 },
      });
    throw new Error(`Unexpected synthetic API request: ${path}`);
  });
  return {
    origin: origin.origin,
    setState(next: typeof state) {
      state = next;
      release();
    },
  };
}

const lookups = [
  {
    resource: "people",
    label: "Person to update",
    loading: "Loading people...",
    failed: "People lookup failed. Retry loading choices.",
    empty: "No people available",
    item: { id: "person", displayName: "Synthetic person" },
    option: "Synthetic person",
  },
  {
    resource: "residents",
    label: "Resident for local login",
    loading: "Loading residents...",
    failed: "Resident lookup failed. Retry loading choices.",
    empty: "No residents available",
    item: { id: "resident", displayName: "Synthetic resident" },
    option: "Synthetic resident",
  },
  {
    resource: "households",
    label: "Household for member",
    loading: "Loading households...",
    failed: "Household lookup failed. Retry loading choices.",
    empty: "No households available",
    item: { id: "household", name: "Synthetic household", version: "v1" },
    option: "Synthetic household",
  },
  {
    resource: "leases",
    label: "Lease",
    loading: "Loading leases...",
    failed: "Lease lookup failed. Retry loading choices.",
    empty: "No leases available for occupancy",
    item: {
      id: "lease",
      unitNumber: "101",
      householdName: "Synthetic household",
      residentNames: [],
      from: "2026-01-01",
      until: "2027-01-01",
      monthlyRent: 1000,
      version: "v1",
      cancelled: false,
    },
    option: "Unit 101 · Synthetic household · 2026-01-01 to 2027-01-01",
  },
];

for (const lookup of lookups) {
  test(`${lookup.resource} choices show all four states and recover`, async ({
    page,
  }, testInfo) => {
    const data = await fixture(
      page,
      `/buildings/${building}/${lookup.resource}`,
      { items: [lookup.item], total: 1, page: 1, pageSize: 100 },
      { items: [], total: 0, page: 1, pageSize: 100 },
    );
    const url = `${data.origin}/residents?buildingId=${building}`;
    await page.goto(url);
    const choices = page.getByRole("combobox", {
      name: lookup.label,
      exact: true,
    });
    await expect(choices).toContainText(lookup.loading);
    await expect(choices).not.toContainText(lookup.empty);
    await choices.scrollIntoViewIfNeeded();
    await page.screenshot({ path: testInfo.outputPath("loading.png") });
    data.setState("error");
    await expect(choices).toContainText(lookup.failed);
    await expect(choices).not.toContainText(lookup.empty);
    await page.screenshot({ path: testInfo.outputPath("error.png") });
    data.setState("empty");
    await page
      .getByRole("button", { name: "Retry resident and lease choices" })
      .click();
    await expect(choices).toContainText(lookup.empty);
    await choices.scrollIntoViewIfNeeded();
    await page.screenshot({ path: testInfo.outputPath("empty.png") });
    data.setState("populated");
    await page.reload();
    await expect(choices).toContainText(lookup.option);
    await expect(choices).not.toContainText(lookup.failed);
    await choices.scrollIntoViewIfNeeded();
    await page.screenshot({ path: testInfo.outputPath("populated.png") });
  });
}

test("floor-edit choices show all four states and recover", async ({
  page,
}, testInfo) => {
  const data = await fixture(page, `/buildings/${building}/map`, map, emptyMap);
  await page.goto(`${data.origin}/properties?buildingId=${building}`);
  const layout = page.getByRole("region", {
    name: "Floor and unit layout choices",
  });
  const floors = layout.getByLabel("Floor to edit");
  const creation = page
    .getByRole("form", { name: "Add unit or shared space" })
    .getByRole("combobox", { name: "Floor", exact: true });
  await expect(floors).toContainText("Loading floors...");
  await expect(creation).toContainText("Loading floors...");
  await layout.scrollIntoViewIfNeeded();
  await page.screenshot({ path: testInfo.outputPath("loading.png") });
  data.setState("error");
  await expect(layout.getByRole("alert")).toContainText(
    "Synthetic dataset temporarily unavailable.",
  );
  await expect(floors).not.toContainText("No floors available");
  await expect(creation).toContainText(
    "Floor lookup failed. Retry loading choices.",
  );
  await page.screenshot({ path: testInfo.outputPath("error.png") });
  data.setState("empty");
  await layout
    .getByRole("button", { name: "Retry floor and unit layout choices" })
    .click();
  await expect(floors).toContainText("No floors available");
  await expect(creation).toContainText("No floors available");
  await layout.scrollIntoViewIfNeeded();
  await page.screenshot({ path: testInfo.outputPath("empty.png") });
  data.setState("populated");
  await page.reload();
  await expect(floors).toContainText("Synthetic floor");
  await expect(creation).toContainText("Synthetic floor");
  await expect(layout.getByLabel("Unit to edit")).toContainText("101");
  await layout.scrollIntoViewIfNeeded();
  await page.screenshot({ path: testInfo.outputPath("populated.png") });
});

test("shared inbox collection shows all four states and recovers", async ({
  page,
}, testInfo) => {
  const data = await fixture(
    page,
    "/notifications",
    {
      items: [
        {
          id: "notification",
          kind: "Repair updated",
          resourceId: null,
          read: false,
          at: "2026-12-25T12:00:00Z",
          version: "v1",
        },
      ],
      total: 1,
      page: 1,
      pageSize: 25,
    },
    { items: [], total: 0, page: 1, pageSize: 25 },
  );
  await page.goto(`${data.origin}/notifications?buildingId=${building}`);
  const collection = page.locator(".collection");
  await expect(collection.getByRole("status")).toHaveText("Loading...");
  await page.screenshot({ path: testInfo.outputPath("loading.png") });
  data.setState("error");
  await expect(collection.getByRole("alert")).toContainText(
    "Synthetic dataset temporarily unavailable.",
  );
  await expect(collection).not.toContainText("No records found.");
  await page.screenshot({ path: testInfo.outputPath("error.png") });
  data.setState("empty");
  await collection
    .getByRole("button", { name: "Retry loading records" })
    .click();
  await expect(collection).toContainText("No records found.");
  await page.screenshot({ path: testInfo.outputPath("empty.png") });
  data.setState("populated");
  await page.reload();
  await expect(collection).toContainText("Repair updated");
  await page.screenshot({ path: testInfo.outputPath("populated.png") });
});
