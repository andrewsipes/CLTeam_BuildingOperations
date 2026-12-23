import { expect, test, type Browser, type Page } from "@playwright/test";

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
    if (!response.ok) throw new Error(`Read failed: ${response.status}`);
    return response.json();
  }, path);
}

test("selected M5 prerequisites persist through the real UI, API and SQL boundary", async ({
  browser,
}, testInfo) => {
  const manager = await signIn(browser, "mihai");
  const resident = await signIn(browser, "ana");
  const administrator = await signIn(browser, "radu");
  try {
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

    const today = new Date();
    const month = new Date(
      Date.UTC(today.getUTCFullYear(), today.getUTCMonth(), 1),
    );
    const previous = new Date(
      Date.UTC(today.getUTCFullYear(), today.getUTCMonth() - 1, 1),
    );
    const iso = (date: Date) => date.toISOString().slice(0, 10);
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
    await manager
      .getByRole("article")
      .first()
      .screenshot({
        path: testInfo.outputPath("manager-named-expense-preview.png"),
      });
    manager.once("dialog", (dialog) => dialog.accept());
    await manager
      .getByRole("button", { name: "Confirm and issue statements" })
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

    const meter = manager.getByRole("form", { name: "Add meter", exact: true });
    await meter.getByLabel("Serial number").fill("SYNTHETIC-M5-BROWSER");
    await meter
      .getByRole("combobox", { name: "Utility", exact: true })
      .selectOption({ label: "cold-water" });
    await meter
      .getByRole("combobox", { name: "Meter scope", exact: true })
      .selectOption({ label: "4B" });
    await meter.getByLabel("Unit of measure").fill("m3");
    await meter.getByLabel("Installed on").fill(iso(today));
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
    const meterPage = await (await refreshedMeters).json();
    const meterCollection = manager.locator("section.collection").filter({
      has: manager.getByRole("columnheader", { name: "Serial", exact: true }),
    });
    await expect(meterCollection).toContainText(`${meterPage.total} records`);
    const meterRow = manager
      .getByRole("row")
      .filter({ hasText: "SYNTHETIC-M5-BROWSER" });
    if ((await meterRow.count()) === 0)
      await meterCollection
        .getByRole("button", { name: "Next", exact: true })
        .click();
    await meterRow.screenshot({
      path: testInfo.outputPath("manager-meter-metadata.png"),
    });
    await meterRow.getByRole("button", { name: "View readings" }).click();
    const reading = manager.getByRole("form", { name: "Record meter reading" });
    const yesterday = new Date(today.getTime() - 86_400_000);
    await reading.getByLabel("Reading period starts").fill(iso(yesterday));
    await reading.getByLabel("Reading period ends").fill(iso(today));
    await reading.getByLabel("Reading date").fill(iso(today));
    await reading.getByLabel("Cumulative reading").fill("1");
    const recordedReading = manager.waitForResponse(
      (r) =>
        r.url().endsWith(`/meters/${meterBody.id}/readings`) &&
        r.request().method() === "POST",
    );
    await reading.getByRole("button", { name: "Save", exact: true }).click();
    expect((await recordedReading).status()).toBe(201);
    const history = await read(manager, `meters/${meterBody.id}/readings`);
    expect(history.items[0].periodFrom).toBe(iso(yesterday));
    expect(history.items[0].periodUntil).toBe(iso(today));
    await manager
      .getByRole("heading", { name: "Meter readings" })
      .locator("..")
      .screenshot({
        path: testInfo.outputPath("manager-meter-and-explicit-period.png"),
      });

    await resident.reload();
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
