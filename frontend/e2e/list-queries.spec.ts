import { expect, test, type Page } from "@playwright/test";
import type { BuildingMap } from "../src/types";

test.use({ channel: process.env.PX01_BROWSER_CHANNEL, actionTimeout: 15_000 });
const building = "53000000-0000-0000-0000-000000000001";
const otherBuilding = "53000000-0000-0000-0000-000000000002";
const units = Array.from({ length: 61 }, (_, index) => ({
  id: `unit-${index}`,
  version: "v1",
  buildingId: building,
  floorId: "floor",
  number: `${index + 1}`.padStart(3, "0"),
  type: "Apartment" as const,
  rooms: 1,
  area: 40 + index,
  x: index * 100,
  y: 0,
  width: 90,
  height: 90,
  isCommonSpace: false,
}));
const map: BuildingMap = {
  floors: [{ id: "floor", version: "v1", name: "Synthetic floor", number: 1 }],
  units,
  occupiedUnitIds: [],
  openWorkOrderUnitIds: [],
  unitStatuses: [],
};

async function fixture(page: Page) {
  const base = process.env.PX01_BASE_URL ?? process.env.SIGNATURE_BASE_URL;
  if (!base) throw new Error("Set PX01_BASE_URL or SIGNATURE_BASE_URL.");
  const origin = new URL(base);
  if (origin.protocol !== "http:" || origin.hostname !== "localhost")
    throw new Error("Synthetic list checks require HTTP localhost.");
  const requests: URL[] = [];
  let state: "loading" | "error" | "empty" | "populated" = "populated";
  let release = () => {};
  const pending = new Promise<void>((resolve) => {
    release = resolve;
  });
  await page.route("**/config.json", (route) =>
    route.fulfill({ json: { mode: "Local" } }),
  );
  await page.route("**/api/v1/**", async (route) => {
    const url = new URL(route.request().url());
    requests.push(url);
    const path = url.pathname.slice("/api/v1".length);
    const selected = url.searchParams.get("buildingId") ?? building;
    if (path === "/auth/session")
      return route.fulfill({
        json: { signedIn: true, name: "Synthetic staff" },
      });
    if (path === "/me")
      return route.fulfill({
        json: {
          id: "staff",
          personId: "person",
          roles: [
            { id: "admin", role: "Administrator", buildingId: null },
            ...[building, otherBuilding].map((id) => ({
              id,
              role: "BuildingManager",
              buildingId: id,
            })),
          ],
        },
      });
    if (path === "/notifications/unread-count")
      return route.fulfill({ json: { count: 0 } });
    if (path.endsWith("/map")) return route.fulfill({ json: map });
    if (path.endsWith("/billing-settings"))
      return route.fulfill({ json: { dueDays: 30, version: "v1" } });
    if (path === "/settings/catalog") return route.fulfill({ json: [] });
    if (path === "/billing/filter-options")
      return route.fulfill({
        json: {
          units: units.map(({ id, number }) => ({ id, number })),
          meterUtilities: [selected === building ? "water" : "electricity"],
          tariffUtilities: ["water"],
        },
      });
    if (path === "/meters" && state === "loading") await pending;
    if (path === "/meters" && state === "error")
      return route.fulfill({
        status: 503,
        headers: { "X-Correlation-ID": "px01-synthetic" },
        json: {
          title: "Service unavailable",
          status: 503,
          detail: "Synthetic meter page unavailable.",
          traceId: "px01-synthetic",
        },
      });
    const pageNumber = Number(url.searchParams.get("page") ?? 1);
    const pageSize = Number(url.searchParams.get("pageSize") ?? 25);
    const search =
      url.searchParams.get("search") ?? url.searchParams.get("q") ?? "";
    let rows: { id: string }[];
    if (path === "/buildings")
      rows = [building, otherBuilding].map((id, index) => ({
        id,
        version: "v1",
        name: `Synthetic building ${index + 1}`,
        address: "Example Lane",
      }));
    else if (path === "/meters")
      rows =
        state === "empty"
          ? []
          : units
              .map((unit, index) => ({
                id: `meter-${index}`,
                version: "v1",
                unitId: unit.id,
                serialNumber: `Synthetic meter ${index.toString().padStart(3, "0")}`,
                utility: selected === building ? "water" : "electricity",
                unitOfMeasure: "m3",
                installedOn: "2026-03-15",
                retiredOn: null,
              }))
              .filter((meter) => meter.serialNumber.includes(search));
    else if (path === "/statements")
      rows = units.map((unit) => ({
        id: `statement-${unit.id}`,
        unitId: unit.id,
        issuedAt: "2026-03-15T12:00:00Z",
        total: 100,
        adjustmentTotal: 0,
        balance: 100,
        overdue: false,
      }));
    else if (path === "/tariffs")
      rows = units.map((unit) => ({
        id: `tariff-${unit.id}`,
        utility: "water",
        effectiveFrom: "2026-03-15",
        rate: 1,
      }));
    else if (path === "/billing-runs")
      rows = units.map((unit) => ({
        id: `run-${unit.id}`,
        from: "2026-02-01",
        until: "2026-03-01",
        issuedAt: "2026-03-15T12:00:00Z",
        dueDate: "2026-04-15",
        allocation: "Equal",
        sharedCost: 0,
      }));
    else if (path === `/buildings/${building}/units`)
      rows = units.filter((unit) => unit.number.includes(search));
    else if (path === "/people")
      rows = units.map((unit, index) => ({
        id: `person-${index}`,
        displayName: `Synthetic contact ${index}`,
        email: `contact-${index}@example.invalid`,
        isResident: true,
        isOwner: false,
        unit: unit.id,
      }));
    else if (/\/(people|residents|households|leases|lease-drafts)$/.test(path))
      rows = [];
    else throw new Error(`Unexpected synthetic API request: ${path}`);
    if (
      ["newest", "number-desc", "name-desc"].includes(
        url.searchParams.get("sort") ?? "",
      )
    )
      rows.reverse();
    return route.fulfill({
      json: {
        items: rows.slice((pageNumber - 1) * pageSize, pageNumber * pageSize),
        total: rows.length,
        pageNumber,
        pageSize,
      },
    });
  });
  return {
    origin: origin.origin,
    requests,
    setState(next: typeof state) {
      state = next;
      if (next !== "loading") release();
    },
  };
}

test("billing tables fetch bounded pages, retain all view states and reset scoped controls", async ({
  page,
}, testInfo) => {
  const data = await fixture(page);
  data.setState("loading");
  await page.goto(`${data.origin}/billing?buildingId=${building}`);
  await expect(
    page.getByText("Loading meters...", { exact: true }),
  ).toBeVisible();
  await page.locator("#billing-meters").scrollIntoViewIfNeeded();
  await page.screenshot({ path: testInfo.outputPath("loading.png") });
  data.setState("error");
  await expect(
    page.locator("#billing-meters").getByRole("alert"),
  ).toContainText("Synthetic meter page unavailable.");
  await page.screenshot({ path: testInfo.outputPath("error.png") });
  data.setState("empty");
  await page.getByRole("button", { name: "Retry loading records" }).click();
  await expect(
    page.getByRole("region", { name: "Meters records" }),
  ).toContainText("No records found.");
  await page.screenshot({ path: testInfo.outputPath("empty.png") });
  data.setState("populated");
  await page.reload();
  const meters = page.getByRole("region", { name: "Meters records" });
  await expect(meters.getByRole("row")).toHaveCount(26);
  for (const resource of [
    "/statements",
    "/meters",
    "/tariffs",
    "/billing-runs",
  ]) {
    const reads = data.requests.filter((url) =>
      url.pathname.endsWith(resource),
    );
    expect(reads.every((url) => url.searchParams.get("page") === "1")).toBe(
      true,
    );
    expect(
      reads.every((url) => url.searchParams.get("pageSize") === "25"),
    ).toBe(true);
  }
  await page
    .getByRole("group", { name: "Meters pages" })
    .getByText("Next")
    .click();
  await expect(meters).toContainText("Synthetic meter 025");
  await page
    .getByLabel("Search meters", { exact: true })
    .fill("Synthetic meter 060");
  await expect(meters.getByRole("row")).toHaveCount(2);
  await expect(meters).toContainText("Synthetic meter 060");
  await page
    .getByRole("combobox", { name: "Sort meters", exact: true })
    .selectOption("newest");
  await page.getByLabel("Rows per page for meters").selectOption("50");
  await expect(page.getByRole("group", { name: "Meters pages" })).toContainText(
    "Page 1",
  );
  await page.getByLabel("Meters from date").fill("2026-03-16");
  await page.getByLabel("Meters to date").fill("2026-03-15");
  await expect(
    page.locator("#billing-meters").getByRole("alert"),
  ).toContainText("From date must be on or before To date.");
  await page.getByRole("button", { name: "Clear meters filters" }).click();
  await expect(meters.getByRole("row")).toHaveCount(51);
  await page.screenshot({ path: testInfo.outputPath("populated.png") });
  await page.goto(`${data.origin}/billing?buildingId=${otherBuilding}`);
  await expect(page.getByLabel("Filter meters by utility")).toContainText(
    "electricity",
  );
  await expect(page.getByLabel("Filter meters by utility")).not.toContainText(
    "water",
  );
  await expect(page.getByLabel("Search meters", { exact: true })).toHaveValue(
    "",
  );
  await page.setViewportSize({ width: 390, height: 844 });
  await meters.focus();
  await expect(meters).toBeFocused();
  expect(
    await page.evaluate(
      () => document.documentElement.scrollWidth <= window.innerWidth,
    ),
  ).toBe(true);
  await page.screenshot({ path: testInfo.outputPath("mobile.png") });
});

test("inventory paging preserves complete map geometry and contact choices page on demand", async ({
  page,
}) => {
  const data = await fixture(page);
  await page.goto(`${data.origin}/properties?buildingId=${building}`);
  const inventory = page.getByRole("region", {
    name: "Unit inventory records",
  });
  await expect(inventory.getByRole("row")).toHaveCount(26);
  await expect(
    page
      .getByRole("img", { name: "Synthetic floor unit layout" })
      .locator("rect"),
  ).toHaveCount(61);
  await page
    .getByRole("group", { name: "Unit inventory pages" })
    .getByText("Next")
    .click();
  await expect(inventory).toContainText("026");
  await page.getByLabel("Search unit inventory").fill("061");
  await expect(inventory.getByRole("row")).toHaveCount(2);
  await page.goto(`${data.origin}/administration?buildingId=${building}`);
  const residents = page.getByRole("region", {
    name: "Residents",
    exact: true,
  });
  const contacts = residents.getByLabel("Select residents contact");
  await expect(contacts.getByRole("option")).toHaveCount(26);
  await residents.getByRole("button", { name: "Next", exact: true }).click();
  await expect(contacts).toContainText("Synthetic contact 25");
  await residents
    .getByLabel("Sort residents contacts")
    .selectOption("name-desc");
  await expect(contacts).toContainText("Synthetic contact 60");
  await expect(
    residents.getByRole("group", { name: "Residents contact pages" }),
  ).toContainText("Page 1");
});
