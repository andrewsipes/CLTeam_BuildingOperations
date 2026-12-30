import { expect, test, type Page } from "@playwright/test";
import { readFile } from "node:fs/promises";
import { setTimeout as delay } from "node:timers/promises";

const building = "53000000-0000-0000-0000-000000000001";
const unit = "53000000-0000-0000-0000-0000000003f8";
const neighbor = "53000000-0000-0000-0000-0000000003e8";
const href = `/map/${unit}?buildingId=${building}`;
let nextSignInAt = 0;

function fixture() {
  const { SIGNATURE_BASE_URL, DEMO_PASSWORD } = process.env;
  if (!SIGNATURE_BASE_URL || !DEMO_PASSWORD)
    throw new Error("Disposable localhost origin and demo password required.");
  const url = new URL(SIGNATURE_BASE_URL);
  if (url.protocol !== "http:" || url.hostname !== "localhost")
    throw new Error("Use only a disposable localhost fixture.");
  return { origin: url.origin, password: DEMO_PASSWORD };
}

async function signIn(page: Page, username: string) {
  await delay(Math.max(0, nextSignInAt - Date.now()));
  const form = page.getByRole("form", { name: "Sign in" });
  await form.getByLabel("Username").fill(username);
  await form.getByLabel("Password").fill(fixture().password);
  nextSignInAt = Date.now() + 6500;
  await form.getByLabel("Password").press("Enter");
  await expect(
    page.getByRole("navigation", { name: "Main navigation" }),
  ).toBeVisible();
}

test("M2-07: manager opens the full page from the map with mouse and keyboard", async ({
  browser,
}, testInfo) => {
  const page = await browser.newPage({
    baseURL: fixture().origin,
    timezoneId: "America/Los_Angeles",
  });
  const errors: string[] = [];
  page.on("pageerror", (error) => errors.push(error.message));
  try {
    await page.goto("/sign-in");
    await signIn(page, "mihai");
    await page.goto(`/map?buildingId=${building}`);
    const anchor = page.locator(`svg a[href="${href}"]`);
    await anchor.click();
    const popup = page.getByRole("dialog");
    await expect(popup).toBeVisible();
    await popup.getByRole("button", { name: "Close unit details" }).click();
    await anchor.focus();
    await page.keyboard.press("Enter");
    await expect(popup).toBeVisible();
    const fullPage = popup.getByRole("link", {
      name: "Open full unit details",
    });
    await fullPage.focus();
    await page.keyboard.press("Enter");
    await expect(page).toHaveURL(new RegExp(`/map/${unit}\\?`));
    for (const name of [
      "Current lease",
      "Open work orders",
      "Past work orders",
      "Meters and recent readings",
      "Recent statements",
      "Unit history",
    ]) {
      const section = page.getByRole("region", { name, exact: true });
      await expect(section).toBeVisible();
      await expect(section.getByRole("status")).toHaveCount(0);
      await expect(section.getByRole("alert")).toHaveCount(0);
    }
    await expect(
      page.getByRole("region", { name: "Current lease" }),
    ).toContainText("Monthly rent");
    const lease = page.getByRole("region", { name: "Current lease" });
    await expect(lease.locator("dd").first()).toHaveText(/^\d{4}-\d{2}-\d{2}$/);
    await expect(lease.locator("dd").nth(1)).toHaveText(/^\d{4}-\d{2}-\d{2}$/);
    await expect(
      page.getByRole("region", { name: "Meters and recent readings" }),
    ).toContainText("most recent readings");
    await expect(
      page.getByRole("region", { name: "Recent statements" }),
    ).toContainText("Outstanding");
    await page.screenshot({
      path: testInfo.outputPath("unit-details-manager.png"),
      fullPage: true,
    });
    const meters = page.getByRole("region", {
      name: "Meters and recent readings",
    });
    const waterMeter = meters.getByRole("article").filter({
      hasText: "DEMO-1-4B-WATER",
    });
    await expect(waterMeter).toHaveCount(1);
    await waterMeter
      .getByRole("button", { name: "Show all reading history" })
      .click();
    await expect(
      waterMeter.getByRole("button", { name: "Hide reading history" }),
    ).toBeVisible();
    await expect(waterMeter.getByRole("status")).toHaveCount(0);
    await expect(waterMeter.getByRole("alert")).toHaveCount(0);
    await waterMeter.getByRole("button", { name: "Next", exact: true }).click();
    await expect(waterMeter).toContainText("Page 2");
    const statements = page.getByRole("region", { name: "Recent statements" });
    await statements.getByRole("button", { name: "Next", exact: true }).click();
    await expect(statements).toContainText("Page 2");
    await page.setViewportSize({ width: 390, height: 844 });
    expect(
      await page.evaluate(
        () => document.documentElement.scrollWidth <= window.innerWidth,
      ),
    ).toBe(true);
    await page.screenshot({
      path: testInfo.outputPath("unit-details-mobile.png"),
      fullPage: true,
    });
    await page.reload();
    await expect(
      page.getByRole("heading", { name: "Unit 4B", exact: true }),
    ).toBeVisible();
    expect(errors).toEqual([]);
  } finally {
    await page.close();
  }
});

test("M3-08: manager attaches a PDF, stale upload recovers, and the resident downloads the original bytes", async ({
  browser,
}, testInfo) => {
  const staffContext = await browser.newContext({ baseURL: fixture().origin });
  const staff = await staffContext.newPage();
  const staleStaff = await staffContext.newPage();
  const resident = await browser.newPage({ baseURL: fixture().origin });
  try {
    const objects = [
      "<< /Type /Catalog /Pages 2 0 R >>",
      "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
      "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] >>",
    ];
    let text = "%PDF-1.4\n";
    const offsets = objects.map((object, index) => {
      const offset = text.length;
      text += `${index + 1} 0 obj\n${object}\nendobj\n`;
      return `${String(offset).padStart(10, "0")} 00000 n \n`;
    });
    const xref = text.length;
    const pdf = Buffer.from(
      `${text}xref\n0 4\n0000000000 65535 f \n${offsets.join("")}trailer\n<< /Size 4 /Root 1 0 R >>\nstartxref\n${xref}\n%%EOF\n`,
    );
    await staff.goto("/sign-in");
    await signIn(staff, "mihai");
    const lease = await staff.evaluate(async (unitId) => {
      const response = await fetch(`/api/v1/units/${unitId}/leases`);
      if (!response.ok) throw new Error("Could not read seeded leases.");
      const leases: {
        items: {
          id: string;
          cancelled: boolean;
          from: string;
          until: string;
        }[];
      } = await response.json();
      const today = new Date().toISOString().slice(0, 10);
      return leases.items.find(
        (candidate) =>
          !candidate.cancelled &&
          candidate.from <= today &&
          today < candidate.until,
      )?.id;
    }, unit);
    expect(lease).toBeTruthy();
    const leasePage = `/residents?leaseId=${lease}`;
    for (const manager of [staff, staleStaff]) {
      await manager.goto(leasePage);
      await manager.getByText("Signed lease PDF", { exact: true }).click();
      const input = manager.getByLabel("PDF document");
      await expect(input).toHaveAccessibleDescription(
        /Do not upload real leases or personal data/,
      );
      await input.setInputFiles({
        name: "synthetic-lease.pdf",
        mimeType: "application/pdf",
        buffer: pdf,
      });
    }
    await staleStaff
      .getByRole("main")
      .screenshot({ path: testInfo.outputPath("m3-08-upload-warning.png") });
    await staff
      .getByRole("button", { name: "Attach PDF", exact: true })
      .click();
    await expect(staff.getByText("Signed lease PDF attached.")).toBeVisible();
    await expect(
      staff.getByRole("button", { name: "Download signed PDF" }),
    ).toBeVisible();
    await staff
      .getByRole("main")
      .screenshot({ path: testInfo.outputPath("m3-08-attached.png") });

    await staleStaff
      .getByRole("button", { name: "Attach PDF", exact: true })
      .click();
    await expect(
      staleStaff.getByRole("button", { name: "Download signed PDF" }),
    ).toBeVisible();
    await expect(staleStaff.getByRole("main").getByRole("alert")).toContainText(
      "A signed PDF is already attached to this lease.",
    );
    await expect(
      staleStaff.getByRole("button", { name: "Attach PDF", exact: true }),
    ).toHaveCount(0);
    await staleStaff
      .getByRole("main")
      .screenshot({ path: testInfo.outputPath("m3-08-upload-recovery.png") });

    await resident.goto(leasePage);
    await signIn(resident, "ana");
    await resident.getByText("Signed lease PDF", { exact: true }).click();
    await expect(
      resident.getByRole("button", { name: "Attach PDF", exact: true }),
    ).toHaveCount(0);
    const downloaded = resident.waitForEvent("download");
    await resident.getByRole("button", { name: "Download signed PDF" }).click();
    const file = await downloaded;
    expect(file.suggestedFilename()).toMatch(/^lease-[0-9a-f-]{36}\.pdf$/);
    const downloadedPath = await file.path();
    if (!downloadedPath)
      throw new Error("Browser did not retain the download.");
    expect(await readFile(downloadedPath)).toEqual(pdf);
  } finally {
    await Promise.all([staffContext.close(), resident.close()]);
  }
});

test("M3-05: manager can answer who lived in unit 4B on March 1", async ({
  browser,
}, testInfo) => {
  const page = await browser.newPage({ baseURL: fixture().origin });
  try {
    const reference = process.env.DEMO_REFERENCE_DATE;
    if (!reference) throw new Error("Disposable demo reference date required.");
    const year = Number(reference.slice(0, 4));
    // The shared lifecycle scenario can end 4B's lease after the seed date.
    const marchYear = reference < `${year}-03-01` ? year - 1 : year;
    await page.goto(href);
    await signIn(page, "mihai");
    const lookup = page.getByRole("region", {
      name: "Occupancy history by date",
    });
    await lookup.getByLabel("Date to look up").fill(`${marchYear}-03-01`);
    await lookup.getByRole("button", { name: "Look up date" }).click();
    await expect(
      lookup.getByRole("row", { name: "Ana Household occupant, Owner" }),
    ).toBeVisible();
    await expect(
      lookup.getByRole("row", {
        name: /Synthetic resident .*Household occupant/,
      }),
    ).toBeVisible();
    await lookup.screenshot({
      path: testInfo.outputPath("m3-05-occupancy-history.png"),
    });
    // The former owner period begins three years before the seed month.
    await lookup.getByLabel("Date to look up").fill(`${year - 4}-03-01`);
    await lookup.getByRole("button", { name: "Look up date" }).click();
    await expect(lookup.getByText("No records found.")).toBeVisible();
    await expect(lookup.getByRole("status")).toHaveText("Page 1 · 0 records");

    // Isolate keyboard paging from the size of the seeded 4B household.
    const secondPage = Promise.withResolvers<void>();
    await page.route(
      (url) => url.pathname.endsWith("/occupancy-history"),
      async (route) => {
        const pageNumber = Number(
          new URL(route.request().url()).searchParams.get("page"),
        );
        if (pageNumber === 2) await secondPage.promise;
        const count = pageNumber === 1 ? 25 : 1;
        await route.fulfill({
          json: {
            items: Array.from({ length: count }, (_, index) => ({
              id: `${pageNumber}-${index}`,
              displayName: `Synthetic occupant ${pageNumber}-${index}`,
              isOccupant: true,
              isOwner: false,
            })),
            pageNumber,
            pageSize: 25,
            total: 26,
          },
        });
      },
    );
    const status = lookup.getByRole("status");
    const next = lookup.getByRole("button", { name: "Next" });
    const previous = lookup.getByRole("button", { name: "Previous" });
    try {
      await lookup.getByRole("button", { name: "Look up date" }).press("Enter");
      await expect(status).toHaveText("Page 1 · 26 records");
      await next.press("Enter");
      await expect(status).toHaveText("Loading...");
      await expect(next).toBeFocused();
      await expect(next).toBeDisabled();
      secondPage.resolve();
      await expect(status).toHaveText("Page 2 · 26 records");
      await expect(next).toBeFocused();
      await expect(next).toBeDisabled();
      await expect(lookup.getByText("Synthetic occupant 2-0")).toBeVisible();
      await previous.press("Enter");
      await expect(status).toHaveText("Page 1 · 26 records");
      await expect(previous).toBeFocused();
    } finally {
      secondPage.resolve();
    }
  } finally {
    await page.close();
  }
});

test("M2-07: direct unit URL survives sign-in and residents cannot read a neighbor's private sections", async ({
  browser,
}, testInfo) => {
  const page = await browser.newPage({ baseURL: fixture().origin });
  try {
    await page.goto(href);
    await signIn(page, "ana");
    await expect(page).toHaveURL(new RegExp(`/map/${unit}\\?`));
    await expect(
      page.getByRole("region", { name: "Current lease" }),
    ).toContainText("Monthly rent");
    await expect(
      page.getByRole("region", { name: "Occupancy history by date" }),
    ).toHaveCount(0);
    const roster = await page.evaluate(
      async ({ building, unit }) =>
        (
          await fetch(
            `/api/v1/buildings/${building}/units/${unit}/occupancy-history?on=2026-03-01`,
          )
        ).status,
      { building, unit },
    );
    expect(roster).toBe(403);
    await page.goto(`/map/${neighbor}?buildingId=${building}`);
    await expect(
      page.getByRole("region", { name: "Current lease" }),
    ).toContainText("restricted");
    await expect(
      page.getByRole("region", { name: "Recent statements" }),
    ).toContainText("restricted");
    const statuses = await page.evaluate(
      async ({ building, neighbor }) =>
        Promise.all(
          ["meters", "statements", "history"].map(async (section) => {
            const response = await fetch(
              `/api/v1/buildings/${building}/units/${neighbor}/${section}`,
            );
            return response.status;
          }),
        ),
      { building, neighbor },
    );
    expect(statuses).toEqual([403, 403, 403]);
    await page.screenshot({
      path: testInfo.outputPath("unit-details-resident-restricted.png"),
      fullPage: true,
    });
  } finally {
    await page.close();
  }
});

test("M2-07: assigned technicians see repairs without lease, meter or financial data", async ({
  browser,
}) => {
  const page = await browser.newPage({ baseURL: fixture().origin });
  try {
    await page.goto("/sign-in");
    await signIn(page, "ioana");
    await page.goto(href);
    await expect(
      page.getByRole("region", { name: "Current lease" }),
    ).toContainText("restricted");
    await expect(
      page.getByRole("region", { name: "Meters and recent readings" }),
    ).toContainText("restricted");
    await expect(
      page.getByRole("region", { name: "Recent statements" }),
    ).toContainText("restricted");
    const status = await page.evaluate(
      async ({ building, unit }) =>
        (await fetch(`/api/v1/buildings/${building}/units/${unit}/statements`))
          .status,
      { building, unit },
    );
    expect(status).toBe(403);
  } finally {
    await page.close();
  }
});
