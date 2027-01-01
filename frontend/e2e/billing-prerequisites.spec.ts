import { expect, test, type Browser, type Page } from "@playwright/test";
import { readFile } from "node:fs/promises";

const building = "53000000-0000-0000-0000-000000000001";

test.use({ actionTimeout: 15_000 });

async function signIn(browser: Browser, username: string) {
  const { SIGNATURE_BASE_URL, DEMO_PASSWORD } = process.env;
  if (!SIGNATURE_BASE_URL || !DEMO_PASSWORD)
    throw new Error("Disposable localhost origin and demo password required.");
  const origin = new URL(SIGNATURE_BASE_URL);
  if (origin.protocol !== "http:" || origin.hostname !== "localhost")
    throw new Error("Run only against a disposable localhost fixture.");
  const page = await browser.newPage({ baseURL: origin.origin });
  page.on("requestfailed", (request) => {
    console.error(
      "Browser request failed:",
      new URL(request.url()).pathname,
      request.failure()?.errorText,
    );
  });
  await page.goto("/sign-in");
  const form = page.getByRole("form", { name: "Sign in" });
  await form.getByLabel("Username").fill(username);
  await form.getByLabel("Password").fill(DEMO_PASSWORD);
  const signedIn = page.waitForResponse(
    (response) =>
      response.url().endsWith("/auth/login") &&
      response.request().method() === "POST",
  );
  await form.getByRole("button", { name: "Sign in" }).press("Enter");
  const response = await signedIn;
  expect(response.status()).toBe(200);
  await expect(
    page.getByRole("navigation", { name: "Main navigation" }),
  ).toBeVisible();
  await page.goto(`/billing?buildingId=${building}`);
  await expect(
    page.getByRole("heading", { name: "Billing & utilities" }),
  ).toBeVisible();
  return page;
}

async function read(page: Page, path: string) {
  return page.evaluate(async (path) => {
    const response = await fetch(`/api/v1/${path}`, { cache: "no-store" });
    if (!response.ok)
      throw new Error(
        `Read failed: ${response.status} ${await response.text()}`,
      );
    return response.json();
  }, path);
}

async function expectSeparateShortcutRow(page: Page) {
  const toolbar = page.getByRole("toolbar", { name: "Billing actions" });
  const shortcuts = toolbar.getByRole("group", {
    name: "Billing page shortcuts",
  });
  await expect(shortcuts).toBeVisible();
  const shortcutBounds = await shortcuts.boundingBox();
  const buttonBottom = await toolbar
    .getByRole("button")
    .evaluateAll((buttons) =>
      Math.max(
        ...buttons.map((button) => button.getBoundingClientRect().bottom),
      ),
    );
  if (!shortcutBounds)
    throw new Error("Billing shortcuts have no layout bounds.");
  expect(shortcutBounds.y).toBeGreaterThanOrEqual(buttonBottom);
  for (const link of await shortcuts.getByRole("link").all()) {
    const target = await link.getAttribute("href");
    if (!target) throw new Error("Billing shortcut has no target.");
    await expect(page.locator(target)).toHaveCount(1);
  }
}

async function expectDateFilters(page: Page, title: string, day: string) {
  const collection = page
    .getByRole("group", { name: `${title} filters`, exact: true })
    .locator("..");
  const from = collection.getByLabel(`${title} from date`, { exact: true });
  const until = collection.getByLabel(`${title} to date`, { exact: true });
  await from.fill(day);
  await until.fill(day);
  await expect(collection.getByRole("table")).toBeVisible();
  expect(await collection.getByRole("row").count()).toBeGreaterThan(1);
  await until.fill("1900-01-01");
  await expect(collection.getByRole("alert")).toHaveText(
    "From date must be on or before To date.",
  );
  await expect(collection.getByRole("table")).toHaveCount(0);
  await collection
    .getByRole("button", { name: `Clear ${title.toLowerCase()} filters` })
    .click();
  await expect(from).toHaveValue("");
  await expect(until).toHaveValue("");
  await expect(collection.getByRole("alert")).toHaveCount(0);
  await expect(collection.getByRole("table")).toBeVisible();
}

test("selected M5 prerequisites persist through the real UI, API and SQL boundary", async ({
  browser,
}, testInfo) => {
  const manager = await signIn(browser, "mihai");
  const resident = await signIn(browser, "ana");
  const administrator = await signIn(browser, "radu");
  try {
    await manager.setViewportSize({ width: 1440, height: 1000 });
    await expectSeparateShortcutRow(manager);
    await expect(
      manager.getByLabel("Search statements", { exact: true }),
    ).toBeVisible();
    const records = manager.getByRole("region", {
      name: "Statements records",
      exact: true,
    });
    await expect(records.getByRole("columnheader")).toHaveText([
      "Unit",
      "Issue date (UTC)",
      "Adjusted statement total",
      "Outstanding balance",
      "Status",
      "Details",
    ]);
    const statements = await read(manager, `statements?buildingId=${building}`);
    const firstStatement = statements.items[0];
    const issueDay = new Date(firstStatement.issuedAt)
      .toISOString()
      .slice(0, 10);
    await expectDateFilters(manager, "Statements", issueDay);
    const runs = await read(manager, `billing-runs?buildingId=${building}`);
    await expectDateFilters(
      manager,
      "Billing runs",
      new Date(runs.items[0].issuedAt).toISOString().slice(0, 10),
    );
    const tariffs = await read(manager, `tariffs?buildingId=${building}`);
    await expectDateFilters(
      manager,
      "Tariff history",
      tariffs.items[0].effectiveFrom,
    );
    await expect
      .poll(() =>
        records.evaluate((node) => node.scrollHeight > node.clientHeight),
      )
      .toBe(true);
    await manager.screenshot({
      path: testInfo.outputPath("billing-navigation-desktop.png"),
    });
    await manager
      .getByRole("button", { name: "Update payment terms", exact: true })
      .click();
    const terms = manager.getByRole("form", { name: "Update payment terms" });
    await terms.getByLabel("Days after issue").fill("7");
    const savedTerms = manager.waitForResponse(
      (r) =>
        r.url().endsWith("/billing-settings") && r.request().method() === "PUT",
    );
    await terms.getByRole("button", { name: "Save", exact: true }).click();
    expect((await savedTerms).status()).toBe(200);
    expect(
      (await read(manager, `buildings/${building}/billing-settings`)).dueDays,
    ).toBe(7);
    await expect(manager.getByRole("dialog")).toHaveCount(0);

    const today = new Date();
    const referenceDate = process.env.DEMO_REFERENCE_DATE;
    const reference = new Date(`${referenceDate}T00:00:00Z`);
    if (
      !referenceDate ||
      Number.isNaN(reference.getTime()) ||
      reference.toISOString().slice(0, 10) !== referenceDate
    )
      throw new Error(
        "Supply the disposable fixture's ISO demo reference date.",
      );
    const month = new Date(
      Date.UTC(reference.getUTCFullYear(), reference.getUTCMonth(), 1),
    );
    const previous = new Date(
      Date.UTC(reference.getUTCFullYear(), reference.getUTCMonth() - 1, 1),
    );
    const iso = (date: Date) => date.toISOString().slice(0, 10);
    await manager
      .getByRole("button", { name: "Issue billing period", exact: true })
      .click();
    const preview = manager.getByRole("form", {
      name: "Calculate billing preview",
    });
    await preview.getByLabel("Period starts").fill(iso(previous));
    await preview.getByLabel("Period ends (exclusive)").fill(iso(month));
    await preview.getByRole("button", { name: "Add common expense" }).click();
    await preview
      .getByLabel("Expense 1 name")
      .fill("Synthetic lift maintenance");
    await preview.getByLabel("Expense 1 amount").fill("30");
    await preview.getByRole("button", { name: "Preview charges" }).click();
    await expect(
      manager.getByRole("heading", { name: "Preview (not yet issued)" }),
    ).toBeVisible();
    await expect(
      manager.getByText("Shared Synthetic lift maintenance: 1.00", {
        exact: true,
      }),
    ).toHaveCount(30);
    const previewPopup = manager.getByRole("dialog", {
      name: "Preview (not yet issued)",
    });
    await previewPopup
      .getByLabel("Search preview details")
      .fill("not-a-real-charge");
    await expect(
      previewPopup.getByText(/No matching statements/),
    ).toBeVisible();
    await previewPopup.getByLabel("Search preview details").fill("");
    const unitDetails = previewPopup.locator("details").first();
    await unitDetails.locator("summary").click();
    await expect(unitDetails).not.toHaveAttribute("open");
    await unitDetails.locator("summary").click();
    await expect(unitDetails).toHaveAttribute("open");
    await previewPopup.screenshot({
      path: testInfo.outputPath("billing-preview-popup.png"),
    });
    await manager.setViewportSize({ width: 390, height: 844 });
    expect(
      await manager.evaluate(
        () => document.documentElement.scrollWidth <= window.innerWidth,
      ),
    ).toBe(true);
    await previewPopup.screenshot({
      path: testInfo.outputPath("billing-preview-mobile.png"),
    });
    await manager.setViewportSize({ width: 1440, height: 1000 });
    await manager
      .getByRole("article")
      .first()
      .screenshot({
        path: testInfo.outputPath("manager-named-expense-preview.png"),
      });
    manager.once("dialog", (dialog) => dialog.dismiss());
    await manager
      .getByRole("button", { name: "Confirm and issue statements" })
      .click();
    await expect(previewPopup).toBeVisible();
    await previewPopup
      .getByRole("button", { name: "Minimize preview" })
      .click();
    await expect(previewPopup).toHaveCount(0);
    await manager
      .getByRole("button", { name: "Review preview", exact: true })
      .click();
    await expect(previewPopup).toBeVisible();
    await previewPopup
      .getByRole("button", { name: "Minimize preview" })
      .click();
    await manager.setViewportSize({ width: 390, height: 844 });
    await expectSeparateShortcutRow(manager);
    await manager.screenshot({
      path: testInfo.outputPath("billing-navigation-mobile.png"),
    });
    await manager.setViewportSize({ width: 1440, height: 1000 });
    await manager.route(
      "**/api/v1/billing-runs",
      (route) => route.abort("failed"),
      { times: 1 },
    );
    manager.once("dialog", (dialog) => dialog.accept());
    await manager
      .getByRole("toolbar", { name: "Billing actions" })
      .getByRole("button", { name: "Issue statements", exact: true })
      .click();
    await expect(
      manager.getByRole("alert").filter({ hasText: "Failed to fetch" }),
    ).toBeVisible();
    manager.once("dialog", (dialog) => dialog.accept());
    await manager
      .getByRole("toolbar", { name: "Billing actions" })
      .getByRole("button", { name: "Issue statements", exact: true })
      .click();
    await expect(
      manager.getByRole("button", { name: "Statements issued" }),
    ).toBeVisible();

    await manager
      .getByRole("button", { name: "View statement", exact: true })
      .first()
      .click();
    const payment = manager.getByRole("form", {
      name: "Record simulated payment",
    });
    await payment.getByLabel("Amount (simulation only)").fill("1");
    await payment.getByLabel("Payment method").fill("Cash");
    await payment
      .getByLabel("Payment reference")
      .fill("Synthetic browser receipt");
    const recorded = manager.waitForResponse(
      (r) =>
        r.url().includes("/simulated-payments") &&
        r.request().method() === "POST",
    );
    await payment.getByRole("button", { name: "Simulate payment" }).click();
    const receipt = await recorded;
    expect(receipt.status()).toBe(201);
    const statementPath = new URL(receipt.url()).pathname
      .replace("/api/v1/", "")
      .replace("/simulated-payments", "");
    let detail = await read(manager, statementPath);
    expect(detail.payments[0].reference).toBe("Synthetic browser receipt");
    expect(detail.paid).toBe(1);
    const adjustment = manager.getByRole("form", {
      name: "Add statement adjustment",
    });
    await adjustment.getByLabel("Adjustment amount").fill("-1");
    await adjustment
      .getByLabel("Adjustment reason")
      .fill("Synthetic reasoned credit");
    const adjusted = manager.waitForResponse(
      (r) =>
        r.url().endsWith("/adjustments") && r.request().method() === "POST",
    );
    await adjustment.getByRole("button", { name: "Save", exact: true }).click();
    expect((await adjusted).status()).toBe(201);
    detail = await read(manager, statementPath);
    expect(detail.adjustedTotal).toBe(detail.statement.total - 1);
    expect(detail.balance).toBe(detail.statement.total - 2);
    await expect(manager.getByText(/Synthetic reasoned credit/)).toBeVisible();
    await manager
      .getByRole("heading", { name: "Statement details" })
      .locator("..")
      .screenshot({
        path: testInfo.outputPath("manager-receipt-and-credit.png"),
      });
    await manager
      .getByRole("button", { name: "Close statement", exact: true })
      .click();
    const refreshedStatements = await read(
      manager,
      `statements?buildingId=${building}`,
    );
    const updatedSummary = refreshedStatements.items.find(
      (item: { id: string }) => item.id === detail.statement.id,
    );
    expect(updatedSummary.balance).toBe(detail.balance);
    expect(updatedSummary.issuedAt).toBe(detail.statement.issuedAt);
    await expect(
      records.getByRole("row").nth(1).getByRole("cell").nth(3),
    ).toHaveText(
      new Intl.NumberFormat("en-US", {
        minimumFractionDigits: 2,
        maximumFractionDigits: 2,
      }).format(detail.balance),
    );

    const yesterday = new Date(today.getTime() - 86_400_000);
    const twoDaysAgo = new Date(today.getTime() - 2 * 86_400_000);
    await manager
      .getByRole("button", { name: "Add meter", exact: true })
      .click();
    const meter = manager.getByRole("form", { name: "Add meter", exact: true });
    await meter.getByLabel("Serial number").fill("SYNTHETIC-M5-BROWSER");
    await meter
      .getByRole("combobox", { name: "Utility", exact: true })
      .selectOption({ label: "cold-water" });
    await meter
      .getByRole("combobox", { name: "Meter scope", exact: true })
      .selectOption({ label: "4B" });
    await meter.getByLabel("Unit of measure").fill("m3");
    await meter.getByLabel("Installed on").fill(iso(yesterday));
    const createdMeter = manager.waitForResponse(
      (r) =>
        r.url().endsWith("/api/v1/meters") && r.request().method() === "POST",
    );
    const refreshedMeters = manager.waitForResponse(
      (r) =>
        new URL(r.url()).pathname === "/api/v1/meters" &&
        r.request().method() === "GET",
    );
    await meter.getByRole("button", { name: "Save", exact: true }).click();
    const meterResponse = await createdMeter;
    expect(meterResponse.status()).toBe(201);
    const meterBody = await meterResponse.json();
    for (let attempt = 0; attempt < 5; attempt++) {
      const oversized = await manager.evaluate(async (meterId: string) => {
        const csrfResponse = await fetch("/api/v1/auth/csrf", {
          cache: "no-store",
        });
        if (!csrfResponse.ok) throw new Error("Cannot initialize CSRF.");
        const { token } = await csrfResponse.json();
        const response = await fetch(`/api/v1/meters/${meterId}/readings`, {
          method: "POST",
          headers: {
            "Content-Type": "application/json",
            "X-CSRF-TOKEN": token,
          },
          body: JSON.stringify({ photo: "A".repeat(3_000_000) }),
        });
        return {
          status: response.status,
          problem: await response.json(),
          correlation: response.headers.get("X-Correlation-ID"),
        };
      }, meterBody.id);
      expect(oversized.status).toBe(413);
      expect(oversized.problem.title).toBe("payload_too_large");
      expect(oversized.problem.traceId).toBeTruthy();
      expect(oversized.problem.traceId).toBe(oversized.correlation);
      expect(oversized.problem.detail).toBe(
        "The request body exceeds the allowed size.",
      );
      expect(
        (await read(manager, `meters/${meterBody.id}/readings`)).total,
      ).toBe(0);
    }
    const meterPage = await (await refreshedMeters).json();
    const meterCollection = manager.locator("#billing-meters");
    await expect(meterCollection).toContainText(`${meterPage.total} records`);
    await expectDateFilters(manager, "Meters", iso(yesterday));
    const meterRow = manager
      .getByRole("row")
      .filter({ hasText: "SYNTHETIC-M5-BROWSER" });
    const filteredMeters = manager.waitForResponse((response) => {
      const url = new URL(response.url());
      return (
        url.pathname === "/api/v1/meters" &&
        url.searchParams.get("search") === "SYNTHETIC-M5-BROWSER" &&
        response.request().method() === "GET"
      );
    });
    await meterCollection
      .getByLabel("Search meters", { exact: true })
      .fill("SYNTHETIC-M5-BROWSER");
    const filteredResponse = await filteredMeters;
    expect(filteredResponse.status()).toBe(200);
    expect(await filteredResponse.json()).toMatchObject({
      pageNumber: 1,
      pageSize: 25,
      total: 1,
      items: [{ id: meterBody.id }],
    });
    await expect(meterRow).toBeVisible();
    await expect(
      meterCollection.getByRole("group", { name: "Meters pages" }),
    ).toContainText("Page 1 · 1 records");
    await meterRow.screenshot({
      path: testInfo.outputPath("manager-meter-metadata.png"),
    });
    await meterRow.getByRole("button", { name: "View readings" }).click();
    const modal = manager.getByRole("dialog");
    await expect(modal).toBeVisible();
    await expect(modal).toHaveAccessibleName(
      "Meter readings - SYNTHETIC-M5-BROWSER",
    );
    await expect(modal.getByRole("form")).toHaveCount(0);
    await expect(modal.getByText("No records found.")).toBeVisible();
    await modal.screenshot({
      path: testInfo.outputPath("reading-modal-empty.png"),
    });
    await modal.getByRole("button", { name: "Close readings" }).click();
    await meterRow.getByRole("button", { name: "Record reading" }).click();
    await expect(modal).toHaveAccessibleName(
      "Record meter reading - SYNTHETIC-M5-BROWSER",
    );
    await expect(modal.getByRole("table")).toHaveCount(0);
    const reading = manager.getByRole("form", { name: "Record meter reading" });
    await reading.getByLabel("Reading period starts").fill(iso(twoDaysAgo));
    await reading.getByLabel("Reading period ends").fill(iso(yesterday));
    await reading.getByLabel("Reading date").fill(iso(yesterday));
    await reading.getByLabel("Cumulative reading").fill("1");
    await reading.getByLabel("Reading photo (optional)").setInputFiles({
      name: "spoofed.png",
      mimeType: "image/png",
      buffer: Buffer.from("<svg/>"),
    });
    const rejectedPhoto = manager.waitForResponse(
      (r) =>
        r.url().endsWith(`/meters/${meterBody.id}/readings`) &&
        r.request().method() === "POST",
    );
    await reading.getByRole("button", { name: "Save", exact: true }).click();
    expect((await rejectedPhoto).status()).toBe(400);
    await expect(reading.getByRole("alert")).toBeVisible();
    await expect(reading.getByLabel("Cumulative reading")).toHaveValue("1");
    await modal.screenshot({
      path: testInfo.outputPath("reading-modal-invalid-photo.png"),
    });
    const png = Buffer.from(
      "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aYZkAAAAASUVORK5CYII=",
      "base64",
    );
    await reading.getByLabel("Reading photo (optional)").setInputFiles({
      name: "synthetic-reading.png",
      mimeType: "image/png",
      buffer: png,
    });
    await modal.screenshot({
      path: testInfo.outputPath("manager-record-reading-dialog.png"),
    });
    const recordedReading = manager.waitForResponse(
      (r) =>
        r.url().endsWith(`/meters/${meterBody.id}/readings`) &&
        r.request().method() === "POST",
    );
    await reading.getByRole("button", { name: "Save", exact: true }).click();
    expect((await recordedReading).status()).toBe(201);
    const history = await read(manager, `meters/${meterBody.id}/readings`);
    expect(history.items[0].periodFrom).toBe(iso(twoDaysAgo));
    expect(history.items[0].periodUntil).toBe(iso(yesterday));
    expect(history.items[0].photoContentType).toBe("image/png");
    expect(history.items[0].photo).toBeUndefined();
    await modal.getByRole("button", { name: "Close recording" }).click();
    await expect(
      meterRow.getByRole("button", { name: "Record reading" }),
    ).toBeFocused();
    await meterRow.getByRole("button", { name: "View readings" }).click();
    await expect(modal.getByRole("form")).toHaveCount(0);
    await expectDateFilters(manager, "Readings", iso(yesterday));
    const photoDownload = manager.waitForEvent("download");
    await modal
      .getByRole("button", { name: `Download reading photo ${iso(yesterday)}` })
      .click();
    const downloaded = await photoDownload;
    expect(downloaded.suggestedFilename()).toBe(
      `meter-reading-${iso(yesterday)}.png`,
    );
    const downloadedPath = await downloaded.path();
    expect(downloadedPath).toBeTruthy();
    expect(await readFile(downloadedPath!)).toEqual(png);
    await modal.screenshot({
      path: testInfo.outputPath("manager-meter-and-explicit-period.png"),
    });
    await manager.bringToFront();
    await modal.getByRole("button", { name: "Close readings" }).focus();
    await expect(
      modal.getByRole("button", { name: "Close readings" }),
    ).toBeFocused();
    await manager.keyboard.press("Shift+Tab");
    await expect(
      modal.getByRole("button", {
        name: `Download reading photo ${iso(yesterday)}`,
      }),
    ).toBeFocused();
    await manager.keyboard.press("Tab");
    await expect(
      modal.getByRole("button", { name: "Close readings" }),
    ).toBeFocused();
    await manager.keyboard.press("Escape");
    await expect(modal).toHaveCount(0);
    await expect(
      meterRow.getByRole("button", { name: "View readings" }),
    ).toBeFocused();

    await resident.reload();
    const ownMeter = resident
      .getByRole("row")
      .filter({ hasText: "SYNTHETIC-M5-BROWSER" });
    await ownMeter.getByRole("button", { name: "View readings" }).click();
    const residentModal = resident.getByRole("dialog");
    await expect(residentModal.getByRole("form")).toHaveCount(0);
    await expect(
      residentModal.getByRole("columnheader", { name: "Photo", exact: true }),
    ).toBeVisible();
    await residentModal.getByRole("button", { name: "Close readings" }).click();
    await ownMeter.screenshot({
      path: testInfo.outputPath("resident-separate-reading-actions.png"),
    });
    await ownMeter.getByRole("button", { name: "Record reading" }).click();
    await expect(residentModal).toHaveAccessibleName(
      "Record meter reading - SYNTHETIC-M5-BROWSER",
    );
    await expect(residentModal.getByRole("table")).toHaveCount(0);
    const residentReading = residentModal.getByRole("form", {
      name: "Record meter reading",
    });
    await residentReading
      .getByLabel("Reading period starts")
      .fill(iso(yesterday));
    await residentReading.getByLabel("Reading period ends").fill(iso(today));
    await residentReading.getByLabel("Reading date").fill(iso(today));
    await residentReading.getByLabel("Cumulative reading").fill("2");
    const jpeg = Buffer.from(
      await resident.evaluate(() => {
        const canvas = document.createElement("canvas");
        canvas.width = canvas.height = 1;
        return canvas.toDataURL("image/jpeg").split(",")[1];
      }),
      "base64",
    );
    await residentReading.getByLabel("Reading photo (optional)").setInputFiles({
      name: "synthetic-resident.jpg",
      mimeType: "image/jpeg",
      buffer: jpeg,
    });
    await residentModal.screenshot({
      path: testInfo.outputPath("resident-record-reading-dialog.png"),
    });
    const residentPhotoSaved = resident.waitForResponse(
      (r) =>
        r.url().endsWith(`/meters/${meterBody.id}/readings`) &&
        r.request().method() === "POST",
    );
    await residentReading
      .getByRole("button", { name: "Save", exact: true })
      .click();
    expect((await residentPhotoSaved).status()).toBe(201);
    await residentModal
      .getByRole("button", { name: "Close recording" })
      .click();
    await expect(
      ownMeter.getByRole("button", { name: "Record reading" }),
    ).toBeFocused();
    await ownMeter.getByRole("button", { name: "View readings" }).click();
    await expect(residentModal.getByRole("form")).toHaveCount(0);
    await expect(
      residentModal.getByRole("button", {
        name: `Download reading photo ${iso(today)}`,
      }),
    ).toBeVisible();
    await resident.bringToFront();
    const residentPhotoResponse = resident.waitForResponse(
      (r) => r.url().endsWith("/photo") && r.request().method() === "GET",
    );
    const residentDownload = resident.waitForEvent("download");
    await residentModal
      .getByRole("button", { name: `Download reading photo ${iso(today)}` })
      .click();
    const jpegResponse = await residentPhotoResponse;
    expect(jpegResponse.status()).toBe(200);
    expect(jpegResponse.headers()["content-type"]).toBe("image/jpeg");
    await expect(residentModal.getByRole("alert")).toHaveCount(0);
    const jpegPath = await (await residentDownload).path();
    expect(await readFile(jpegPath!)).toEqual(jpeg);
    await residentModal.screenshot({
      path: testInfo.outputPath("resident-photo-reading-modal.png"),
    });
    await residentModal.getByRole("button", { name: "Close readings" }).click();
    await resident
      .getByRole("button", { name: "View statement", exact: true })
      .first()
      .click();
    const residentPayment = resident.getByRole("form", {
      name: "Record simulated payment",
    });
    await expect(residentPayment.getByLabel("Payment method")).toHaveCount(0);
    await expect(
      resident.getByRole("form", { name: "Add statement adjustment" }),
    ).toHaveCount(0);
    await residentPayment.getByLabel("Amount (simulation only)").fill("1");
    const residentRecorded = resident.waitForResponse(
      (r) =>
        r.url().includes("/simulated-payments") &&
        r.request().method() === "POST",
    );
    await residentPayment
      .getByRole("button", { name: "Simulate payment" })
      .click();
    const providerResponse = await residentRecorded;
    expect(providerResponse.status()).toBe(201);
    const providerStatement = await read(
      resident,
      new URL(providerResponse.url()).pathname
        .replace("/api/v1/", "")
        .replace("/simulated-payments", ""),
    );
    expect(
      providerStatement.payments.some(
        (p: { method: string; reference: string }) =>
          p.method === "Simulation" && p.reference.startsWith("sim-"),
      ),
    ).toBe(true);
    await expect(resident.getByText(/sim-/)).toBeVisible();
    await resident
      .getByRole("heading", { name: "Statement details" })
      .locator("..")
      .screenshot({
        path: testInfo.outputPath("resident-fake-provider-receipt.png"),
      });

    await administrator
      .getByRole("button", { name: "View statement", exact: true })
      .first()
      .click();
    await expect(
      administrator.getByRole("heading", { name: "Statement details" }),
    ).toBeVisible();
    for (const name of [
      "Update payment terms",
      "Add statement adjustment",
      "Record simulated payment",
      "Add meter",
    ])
      await expect(
        administrator.getByRole("form", { name, exact: true }),
      ).toHaveCount(0);
    await administrator
      .getByRole("heading", { name: "Statement details" })
      .locator("..")
      .screenshot({
        path: testInfo.outputPath("administrator-read-only.png"),
      });
  } finally {
    await Promise.all([
      manager.close(),
      resident.close(),
      administrator.close(),
    ]);
  }
});
