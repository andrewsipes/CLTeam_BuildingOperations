import { expect, test, type Page } from "@playwright/test";
import { createRequire } from "node:module";
import { setTimeout as delay } from "node:timers/promises";
import type axe from "axe-core";
import type { BuildingMap } from "../src/types";

declare global {
  interface Window {
    axe: typeof axe;
  }
}

const resolveDependency = createRequire(__filename);
const building = "53000000-0000-0000-0000-000000000001";
const otherBuilding = "53000000-0000-0000-0000-000000000002";
// The production login limiter allows ten attempts per minute across this fixture.
let nextSignInAt = 0;

function fixtureOrigin() {
  const { SIGNATURE_BASE_URL, DEMO_PASSWORD } = process.env;
  if (!SIGNATURE_BASE_URL || !DEMO_PASSWORD)
    throw new Error("Disposable localhost origin and demo password required.");
  const origin = new URL(SIGNATURE_BASE_URL);
  if (origin.protocol !== "http:" || origin.hostname !== "localhost")
    throw new Error("Use only a disposable localhost fixture.");
  return { origin: origin.origin, password: DEMO_PASSWORD };
}

async function signIn(page: Page, username: string) {
  await delay(Math.max(0, nextSignInAt - Date.now()));
  const form = page.getByRole("form", { name: "Sign in" });
  await form.getByLabel("Username").fill(username);
  await form.getByLabel("Password").fill(fixtureOrigin().password);
  nextSignInAt = Date.now() + 6500;
  await form.getByLabel("Password").press("Enter");
  await expect(
    page.getByRole("navigation", { name: "Main navigation" }),
  ).toBeVisible();
}

async function readMap(page: Page, id: string): Promise<BuildingMap> {
  return page.evaluate(async (id) => {
    const response = await fetch(`/api/v1/buildings/${id}/map`, {
      cache: "no-store",
    });
    if (!response.ok) throw new Error(`Map read failed: ${response.status}`);
    return response.json();
  }, id);
}

async function tabTo(page: Page, selector: string) {
  for (let index = 0; index < 120; index++) {
    await page.keyboard.press("Tab");
    if (
      await page
        .locator(selector)
        .evaluateAll((elements) =>
          elements.some((element) => element === document.activeElement),
        )
    )
      return;
  }
  throw new Error(`Keyboard could not reach ${selector}`);
}

for (const [role, username] of [
  ["manager", "mihai"],
  ["administrator", "radu"],
]) {
  test(`M2-04: ${role} creates and positions a unit directly in Edit floor layout`, async ({
    browser,
  }, testInfo) => {
    const page = await browser.newPage({ baseURL: fixtureOrigin().origin });
    const reader = await browser.newPage({ baseURL: fixtureOrigin().origin });
    const pageErrors: string[] = [];
    page.on("pageerror", (error) => pageErrors.push(error.message));
    reader.on("pageerror", (error) => pageErrors.push(error.message));
    try {
      await page.goto("/sign-in");
      await signIn(page, username);
      await page.goto(`/map?buildingId=${building}`);
      const before = await readMap(page, building);
      const floor = before.floors.find((item) => item.number === 2)!;
      await page
        .getByRole("combobox", { name: "Floor", exact: true })
        .selectOption(floor.id);
      await page
        .getByRole("button", { name: "Edit floor layout", exact: true })
        .click();
      await page.getByRole("button", { name: "Add unit", exact: true }).click();
      const form = page.getByRole("form", { name: "Floor layout" });
      await expect(
        form.getByRole("button", { name: "Save layout", exact: true }),
      ).toBeDisabled();
      await expect(
        page.getByText(/Complete the details and valid dimensions/),
      ).toBeVisible();
      await page.getByLabel("Layout x", { exact: true }).fill("200.5");
      await page.getByLabel("Layout y", { exact: true }).fill("240");
      await page.getByLabel("Layout width", { exact: true }).fill("70");
      await page.getByLabel("Layout height", { exact: true }).fill("50");
      await expect(
        form.getByRole("button", { name: "Save layout", exact: true }),
      ).toBeDisabled();
      expect((await readMap(page, building)).units).toHaveLength(
        before.units.length,
      );
      expect(
        await form
          .getByLabel("Unit number or common-area label")
          .evaluate((input: HTMLInputElement) => input.validity.valueMissing),
      ).toBe(true);
      const label = `Map-${username}-${Date.now()}`;
      await form.getByLabel("Unit number or common-area label").fill(label);
      await form.getByLabel("Unit type").selectOption("Storage");
      await form.getByLabel("Room count").fill("0");
      await form.getByLabel("Area (m²)").fill("8.75");
      await page.getByLabel("Layout x", { exact: true }).fill("200.5");
      await page.getByLabel("Layout y", { exact: true }).fill("240");
      await page.getByLabel("Layout width", { exact: true }).fill("70");
      await page.getByLabel("Layout height", { exact: true }).fill("50");
      const draft = page.getByRole("button", {
        name: `${label} (unit)`,
        exact: true,
      });
      await draft.focus();
      await page.keyboard.press("Shift+ArrowRight");
      await expect(page.getByLabel("Layout x", { exact: true })).toHaveValue(
        "210.5",
      );
      expect((await readMap(page, building)).units).toHaveLength(
        before.units.length,
      );
      await page.screenshot({
        path: testInfo.outputPath(`add-unit-${role}.png`),
        fullPage: true,
      });
      const creation = page.waitForResponse(
        (result) =>
          result.url().endsWith(`/floors/${floor.id}/layout`) &&
          result.request().method() === "PUT",
      );
      await form
        .getByRole("button", { name: "Save layout", exact: true })
        .click();
      expect((await creation).status()).toBe(200);
      const saved = (await readMap(page, building)).units.find(
        (item) => item.number === label,
      )!;
      expect(saved).toMatchObject({
        floorId: floor.id,
        type: "Storage",
        rooms: 0,
        area: 8.75,
        x: 210.5,
        y: 240,
        width: 70,
        height: 50,
      });
      await expect(page.getByLabel("Layout object")).toHaveValue(
        `unit:${saved.id}`,
      );
      await page.getByLabel("Layout x", { exact: true }).fill("215.75");
      const position = page.waitForResponse(
        (result) =>
          result.url().endsWith(`/floors/${floor.id}/layout`) &&
          result.request().method() === "PUT",
      );
      await page
        .getByRole("form", { name: "Floor layout" })
        .getByRole("button", { name: "Save layout", exact: true })
        .click();
      expect((await position).status()).toBe(200);
      const updated = await readMap(page, building);
      expect(updated.units).toHaveLength(before.units.length + 1);
      expect(updated.units.find((item) => item.id === saved.id)?.x).toBe(
        215.75,
      );
      await page.reload();
      await page
        .getByRole("combobox", { name: "Floor", exact: true })
        .selectOption(floor.id);
      await expect(
        page.getByRole("link", { name: new RegExp(label) }),
      ).toBeVisible();
      await reader.goto(`/map?buildingId=${building}`);
      await signIn(reader, "ana");
      await reader
        .getByRole("combobox", { name: "Floor", exact: true })
        .selectOption(floor.id);
      await expect(
        reader.getByRole("button", { name: "Edit floor layout" }),
      ).toHaveCount(0);
      expect(
        (await readMap(reader, building)).units.find(
          (item) => item.id === saved.id,
        ),
      ).toMatchObject({ x: 215.75, y: 240, width: 70, height: 50 });
      await expect(
        reader.getByRole("link", { name: new RegExp(label) }),
      ).toBeVisible();
      await page.goto(`/properties?buildingId=${building}`);
      await expect(
        page.getByRole("form", { name: "Add unit or shared space" }),
      ).toBeVisible();
      await page.goto(`/map?buildingId=${building}`);
      await page
        .getByRole("combobox", { name: "Floor", exact: true })
        .selectOption(floor.id);
      await page
        .getByRole("button", { name: "Edit floor layout", exact: true })
        .click();
      const toolbar = page.getByRole("group", {
        name: "Layout toolbar",
        exact: true,
      });
      await expect(
        toolbar.getByRole("button", { name: "Delete unit", exact: true }),
      ).toBeDisabled();
      await toolbar
        .getByRole("combobox", { name: "Layout object" })
        .selectOption(`unit:${saved.id}`);
      const removal = toolbar.getByRole("button", {
        name: "Delete unit",
        exact: true,
      });
      page.once("dialog", (dialog) => dialog.accept());
      await removal.click();
      expect(
        (await readMap(page, building)).units.some(
          (item) => item.id === saved.id,
        ),
      ).toBe(true);
      await expect(
        toolbar.getByRole("option", { name: new RegExp(label) }),
      ).toHaveCount(0);
      page.once("dialog", (dialog) => dialog.accept());
      await page
        .getByRole("button", { name: "Cancel layout changes", exact: true })
        .click();
      await toolbar
        .getByRole("combobox", { name: "Layout object" })
        .selectOption(`unit:${saved.id}`);
      await expect(removal).toBeEnabled();
      page.once("dialog", (dialog) => dialog.accept());
      await removal.click();
      const deletion = page.waitForResponse(
        (result) =>
          result.url().endsWith(`/floors/${floor.id}/layout`) &&
          result.request().method() === "PUT",
      );
      await page
        .getByRole("button", { name: "Save layout", exact: true })
        .click();
      expect((await deletion).status()).toBe(200);
      expect((await readMap(page, building)).units).toHaveLength(
        before.units.length,
      );
      await reader.reload();
      await expect(
        reader.getByRole("link", { name: new RegExp(label) }),
      ).toHaveCount(0);
      await page.screenshot({
        path: testInfo.outputPath("layout-toolbar-unit-deletion.png"),
        fullPage: true,
      });
      const blocked = await page.evaluate(async (unitId) => {
        const csrf = await fetch("/api/v1/auth/csrf").then((response) =>
          response.json(),
        );
        const response = await fetch("/api/v1/work-orders", {
          method: "POST",
          headers: {
            "Content-Type": "application/json",
            "X-CSRF-TOKEN": csrf.token,
          },
          body: JSON.stringify({
            unitId,
            title: "Removed unit must reject new work",
            description: "Synthetic archive lifecycle check",
          }),
        });
        return { status: response.status, problem: await response.json() };
      }, saved.id);
      expect(blocked.status).toBe(409);
      expect(blocked.problem.title).toBe("unit_archived");
      await toolbar
        .getByRole("button", { name: "Restore removed unit", exact: true })
        .click();
      const restore = page.getByRole("dialog", {
        name: "Restore removed unit",
        exact: true,
      });
      await restore.getByLabel("Removed unit").selectOption(saved.id);
      await restore.getByRole("button", { name: "Restore to floor" }).click();
      expect(
        (await readMap(page, building)).units.some(
          (unit) => unit.id === saved.id,
        ),
      ).toBe(false);
      const restoration = page.waitForResponse(
        (result) =>
          result.url().endsWith(`/floors/${floor.id}/layout`) &&
          result.request().method() === "PUT",
      );
      await page
        .getByRole("button", { name: "Save layout", exact: true })
        .click();
      expect((await restoration).status()).toBe(200);
      expect(
        (await readMap(page, building)).units.find(
          (unit) => unit.id === saved.id,
        ),
      ).toMatchObject({
        id: saved.id,
        number: label,
        area: 8.75,
        type: "Storage",
        width: 70,
        height: 50,
        deletedAt: null,
      });
      await reader.reload();
      await expect(
        reader.getByRole("link", { name: new RegExp(label) }),
      ).toBeVisible();
      await page.screenshot({
        path: testInfo.outputPath(`restored-original-unit-${role}.png`),
        fullPage: true,
      });
      page.once("dialog", (dialog) => dialog.accept());
      await toolbar
        .getByRole("button", { name: "Delete unit", exact: true })
        .click();
      const cleanup = page.waitForResponse(
        (result) =>
          result.url().endsWith(`/floors/${floor.id}/layout`) &&
          result.request().method() === "PUT",
      );
      await page
        .getByRole("button", { name: "Save layout", exact: true })
        .click();
      expect((await cleanup).status()).toBe(200);
      expect(pageErrors).toEqual([]);
    } finally {
      await reader.close();
      await page.close();
    }
  });
}

for (const [role, username] of [
  ["manager", "mihai"],
  ["administrator", "radu"],
]) {
  test(`M2-04: ${role} layout drag, database persistence and read-only shared resident map`, async ({
    browser,
  }, testInfo) => {
    const page = await browser.newPage({ baseURL: fixtureOrigin().origin });
    const reader = await browser.newPage({ baseURL: fixtureOrigin().origin });
    const pageErrors: string[] = [];
    page.on("pageerror", (error) => pageErrors.push(error.message));
    reader.on("pageerror", (error) => pageErrors.push(error.message));
    let createdLabel = "";
    try {
      await page.goto("/sign-in");
      await signIn(page, username);
      await page.goto(`/map?buildingId=${building}`);
      const mapBeforeEditing = await readMap(page, building);
      expect(
        mapBeforeEditing.features?.some(
          (feature) =>
            feature.floorId ===
            mapBeforeEditing.floors.find((floor) => floor.number === 1)!.id,
        ),
        "The disposable browser fixture must include structural layout features.",
      ).toBe(true);
      await page
        .getByRole("combobox", { name: "Floor", exact: true })
        .selectOption(
          mapBeforeEditing.floors.find((floor) => floor.number === 1)!.id,
        );
      const originalViewBox = await page
        .locator("svg.floor-map")
        .getAttribute("viewBox");
      const originalFill = await page
        .locator("[data-unit-id] rect")
        .first()
        .getAttribute("fill");
      const originalSize = await page
        .locator("svg.floor-map")
        .evaluate((element) => ({
          width: element.getBoundingClientRect().width,
          available: element.parentElement!.getBoundingClientRect().width,
        }));
      expect(originalSize.width / originalSize.available).toBeGreaterThan(0.8);
      expect(originalSize.width / originalSize.available).toBeLessThan(0.9);
      await page.getByRole("button", { name: "Edit floor layout" }).click();
      await expect(page).toHaveURL(/\/map\?buildingId=/);
      const editor = page.getByRole("region", { name: "Floor layout editor" });
      await expect(editor).toBeVisible();
      const preview = editor.getByLabel("Layout placement preview");
      await expect(page.locator("svg.floor-map")).toHaveCount(1);
      expect(originalViewBox).toBeTruthy();
      const editingViewBox = await preview.getAttribute("viewBox");
      await expect(
        preview.locator('[data-layout-object^="unit:"] rect').first(),
      ).toHaveAttribute("fill", originalFill!);
      expect((await preview.boundingBox())!.width).toBeCloseTo(
        originalSize.width,
        0,
      );
      await expect(
        editor.getByRole("option", { name: "Door", exact: true }),
      ).toHaveCount(0);
      await expect(
        preview.getByRole("img", { name: / \(Door\)$/ }),
      ).toHaveCount(0);
      expect(
        (await readMap(page, building)).features?.map((item) => item.kind),
      ).not.toContain("Door");
      // The first gesture must select and move, without a preparatory click or dropdown.
      for (const object of [
        preview.locator('[data-layout-object^="unit:"]').first(),
        preview.locator('[data-layout-object^="feature:"]').first(),
      ]) {
        await object.scrollIntoViewIfNeeded();
        await object.hover();
        await expect(page.getByRole("tooltip")).toBeVisible();
        await expect(page.getByRole("tooltip")).toContainText("Position:");
        const objectKey = await object.getAttribute("data-layout-object");
        const rect = await object.boundingBox();
        expect(rect).not.toBeNull();
        const current = await readMap(page, building);
        const original = [...current.units, ...(current.features || [])].find(
          (item) => objectKey?.endsWith(`:${item.id}`),
        )!;
        await page.mouse.move(
          rect!.x + rect!.width / 2,
          rect!.y + rect!.height / 2,
        );
        await page.mouse.down();
        await page.mouse.move(
          rect!.x + rect!.width / 2 + 25,
          rect!.y + rect!.height / 2 + 10,
          { steps: 5 },
        );
        await expect(page.getByRole("tooltip")).toHaveCount(0);
        await page.mouse.up();
        await expect(
          editor.getByRole("combobox", { name: "Layout object", exact: true }),
        ).toHaveValue(objectKey!);
        expect(
          Number(
            await editor.getByLabel("Layout x", { exact: true }).inputValue(),
          ),
        ).toBeGreaterThan(original.x);
        expect((await readMap(page, building)).units).toEqual(current.units);
        expect((await readMap(page, building)).features).toEqual(
          current.features,
        );
        page.once("dialog", (dialog) => dialog.accept());
        await editor
          .getByRole("button", { name: "Cancel layout changes" })
          .click();
        await expect(preview).toHaveAttribute("viewBox", editingViewBox!);
        await editor
          .getByRole("combobox", { name: "Layout object", exact: true })
          .selectOption("");
      }
      const firstFeature = preview.getByRole("img").first();
      const featureId = await firstFeature.getAttribute("data-feature-id");
      await firstFeature.click();
      await expect(
        editor.getByRole("combobox", { name: "Layout object", exact: true }),
      ).toHaveValue(`feature:${featureId}`);
      await editor
        .getByRole("combobox", { name: "Layout object", exact: true })
        .selectOption("");
      createdLabel = `Review stairwell ${Date.now()}`;
      await editor
        .getByRole("button", { name: "Add structural feature", exact: true })
        .click();
      const options = page.getByRole("dialog", {
        name: "Add structural feature",
        exact: true,
      });
      await options
        .getByRole("combobox", { name: "Feature kind", exact: true })
        .selectOption("Stairwell");
      await options
        .getByLabel("Feature label", { exact: true })
        .fill(createdLabel);
      await expect(
        options.getByLabel("Feature width (layout units)"),
      ).toHaveCount(0);
      await expect(
        options.getByLabel("Feature height (layout units)"),
      ).toHaveCount(0);
      await options.screenshot({
        path: testInfo.outputPath("structural-feature-options.png"),
      });
      await options
        .getByRole("button", { name: "Add to floor", exact: true })
        .click();
      await expect(options).toHaveCount(0);
      await editor.getByLabel("Layout x", { exact: true }).fill("40");
      await editor
        .getByLabel("Layout y", { exact: true })
        .fill(role === "administrator" ? "400" : "300");
      await editor
        .getByRole("button", { name: "Fit floor", exact: true })
        .click();
      const creation = page.waitForResponse(
        (response) =>
          response
            .url()
            .endsWith(
              `/floors/${mapBeforeEditing.floors.find((floor) => floor.number === 1)!.id}/layout`,
            ) && response.request().method() === "PUT",
      );
      await editor
        .getByRole("button", { name: "Save layout", exact: true })
        .click();
      const response = await creation;
      expect(response.status()).toBe(200);
      const feature = (await response.json()).features[0];
      expect(feature).toMatchObject({ width: 90, height: 80 });
      await expect(
        editor.getByLabel("Layout width", { exact: true }),
      ).toHaveCount(0);
      await expect(
        editor.getByLabel("Layout height", { exact: true }),
      ).toHaveCount(0);
      await expect(
        editor.getByRole("combobox", { name: "Layout object", exact: true }),
      ).toHaveValue(`feature:${feature.id}`);
      const initialBounds = await preview.getAttribute("viewBox");
      const initialWidth = Number(initialBounds!.split(" ")[2]);
      const beforeDragX = initialWidth - feature.width - 80;
      await editor
        .getByLabel("Layout x", { exact: true })
        .fill(String(beforeDragX));
      const shape = preview.locator(`[data-feature-id="${feature.id}"]`);
      await shape.scrollIntoViewIfNeeded();
      const rectangle = await shape.boundingBox();
      expect(rectangle).not.toBeNull();
      await page.mouse.move(
        rectangle!.x + rectangle!.width / 2,
        rectangle!.y + rectangle!.height / 2,
      );
      await page.mouse.down();
      await page.mouse.move(
        rectangle!.x + rectangle!.width / 2 + 35,
        rectangle!.y + rectangle!.height / 2 + 12,
        { steps: 5 },
      );
      await expect(preview).toHaveAttribute("viewBox", initialBounds!);
      await page.mouse.up();
      expect(
        Number(
          await editor.getByLabel("Layout x", { exact: true }).inputValue(),
        ),
      ).toBeGreaterThan(beforeDragX);
      await preview.focus();
      await preview.press("Shift+ArrowRight");
      const savedX = Number(
        await editor.getByLabel("Layout x", { exact: true }).inputValue(),
      );
      const update = page.waitForResponse(
        (result) =>
          result.url().endsWith(`/floors/${feature.floorId}/layout`) &&
          result.request().method() === "PUT",
      );
      await editor
        .getByRole("button", { name: "Save layout", exact: true })
        .click();
      expect((await update).status()).toBe(200);
      await page.reload();
      await page.getByRole("button", { name: "Edit floor layout" }).click();
      const persisted = await readMap(page, building);
      expect(
        persisted.features?.find((item) => item.id === feature.id),
      ).toMatchObject({ x: savedX, label: createdLabel, kind: "Stairwell" });
      await reader.goto(`/map?buildingId=${building}`);
      await signIn(reader, "ana");
      await expect(
        reader.getByRole("button", { name: "Edit floor layout" }),
      ).toHaveCount(0);
      await expect(
        reader.getByRole("img", { name: `${createdLabel} (Stairs)` }),
      ).toBeVisible();
      expect(
        (await readMap(reader, building)).features?.find(
          (item) => item.id === feature.id,
        )?.x,
      ).toBe(savedX);
      await reader.screenshot({
        path: testInfo.outputPath("shared-read-only-layout.png"),
        fullPage: true,
      });
      await page
        .getByRole("combobox", { name: "Layout object", exact: true })
        .selectOption(`feature:${feature.id}`);
      await page
        .getByRole("region", { name: "Floor layout editor" })
        .screenshot({ path: testInfo.outputPath("manager-layout-editor.png") });
      page.once("dialog", (dialog) => dialog.accept());
      const deletion = page.waitForResponse(
        (result) =>
          result.url().endsWith(`/floors/${feature.floorId}/layout`) &&
          result.request().method() === "PUT",
      );
      await page
        .getByRole("button", {
          name: "Remove layout feature",
          exact: true,
        })
        .click();
      expect(
        (await readMap(page, building)).features?.some(
          (item) => item.id === feature.id,
        ),
      ).toBe(true);
      await editor
        .getByRole("button", { name: "Save layout", exact: true })
        .click();
      expect((await deletion).status()).toBe(200);
      await reader.reload();
      await expect(
        reader.getByRole("img", { name: `${createdLabel} (Stairs)` }),
      ).toHaveCount(0);
      expect(pageErrors).toEqual([]);
      await editor
        .getByRole("button", { name: "Finish editing layout" })
        .click();
      await expect(page.getByLabel("Layout placement preview")).toHaveCount(0);
      await expect(page.locator("svg.floor-map")).toHaveCount(1);
    } finally {
      await reader.close();
      await page.close();
    }
  });
}

test("M2-04: floor draft swaps objects without dialogs and drag snapping never rescales the canvas", async ({
  browser,
}, testInfo) => {
  const page = await browser.newPage({ baseURL: fixtureOrigin().origin });
  let dialogs = 0;
  page.on("dialog", async (dialog) => {
    dialogs++;
    await dialog.dismiss();
  });
  try {
    await page.goto("/sign-in");
    await signIn(page, "mihai");
    await page.goto(`/map?buildingId=${building}`);
    const map = await readMap(page, building);
    const floor = map.floors.find((item) => item.number === 2)!;
    await page
      .getByRole("combobox", { name: "Floor", exact: true })
      .selectOption(floor.id);
    await page
      .getByRole("button", { name: "Edit floor layout", exact: true })
      .click();
    const editor = page.getByRole("region", { name: "Floor layout editor" });
    const preview = editor.getByLabel("Layout placement preview");
    const labels = [`Draft A ${Date.now()}`, `Draft B ${Date.now()}`];
    const save = async () => {
      const request = page.waitForResponse(
        (response) =>
          response.url().endsWith(`/floors/${floor.id}/layout`) &&
          response.request().method() === "PUT",
      );
      await editor
        .getByRole("button", { name: "Save layout", exact: true })
        .click();
      expect((await request).status()).toBe(200);
      await expect(
        editor.getByRole("button", { name: "Save layout", exact: true }),
      ).toBeDisabled();
    };
    for (let index = 0; index < 2; index++) {
      await editor
        .getByRole("button", { name: "Add structural feature", exact: true })
        .click();
      const options = page.getByRole("dialog", {
        name: "Add structural feature",
        exact: true,
      });
      await options
        .getByLabel("Feature label", { exact: true })
        .fill(labels[index]);
      await options
        .getByRole("button", { name: "Add to floor", exact: true })
        .click();
      await editor
        .getByLabel("Layout x", { exact: true })
        .fill(String(40 + index * 100));
      await editor.getByLabel("Layout y", { exact: true }).fill("700");
      await editor.getByLabel("Layout width", { exact: true }).fill("40");
      await editor.getByLabel("Layout height", { exact: true }).fill("30");
    }
    expect(
      (await readMap(page, building)).features?.some((item) =>
        labels.includes(item.label),
      ),
    ).toBe(false);
    await save();
    const features = (await readMap(page, building)).features!.filter((item) =>
      labels.includes(item.label),
    );
    const first = features.find((item) => item.label === labels[0])!;
    const second = features.find((item) => item.label === labels[1])!;
    const choose = (id: string) =>
      editor
        .getByRole("combobox", { name: "Layout object", exact: true })
        .selectOption(`feature:${id}`);
    await choose(first.id);
    await editor.getByLabel("Layout x", { exact: true }).fill("140");
    await expect(
      editor.getByRole("button", { name: "Save layout", exact: true }),
    ).toBeDisabled();
    await choose(second.id);
    await editor.getByLabel("Layout x", { exact: true }).fill("40");
    expect(dialogs).toBe(0);
    await save();
    const swapped = (await readMap(page, building)).features!;
    expect(swapped.find((item) => item.id === first.id)!.x).toBe(140);
    expect(swapped.find((item) => item.id === second.id)!.x).toBe(40);
    await editor
      .getByRole("button", { name: "Fit floor", exact: true })
      .click();
    const fixedViewBox = await preview.getAttribute("viewBox");
    const stationary = preview.locator(
      `[data-layout-object="feature:${second.id}"]`,
    );
    const moving = preview.locator(
      `[data-layout-object="feature:${first.id}"]`,
    );
    await choose(first.id);
    const dragTo = async (targetX: number, alt = false) => {
      await moving.scrollIntoViewIfNeeded();
      const originalBox = await stationary.boundingBox();
      const gesture = await moving.evaluate((element, targetX) => {
        if (!(element instanceof SVGElement))
          throw new Error("Expected an SVG object.");
        const svg = element.ownerSVGElement!;
        const rect = element.getBoundingClientRect();
        const x = Number(element.querySelector("rect")!.getAttribute("x"));
        return {
          x: rect.x + rect.width / 2,
          y: rect.y + rect.height / 2,
          dx: (targetX - x) * svg.getScreenCTM()!.a,
        };
      }, targetX);
      if (alt) await page.keyboard.down("Alt");
      await page.mouse.move(gesture.x, gesture.y);
      await page.mouse.down();
      await page.mouse.move(gesture.x + gesture.dx, gesture.y, { steps: 8 });
      await expect(preview).toHaveAttribute("viewBox", fixedViewBox!);
      expect(await stationary.boundingBox()).toEqual(originalBox);
      await page.mouse.up();
      if (alt) await page.keyboard.up("Alt");
      await expect(preview).toHaveAttribute("viewBox", fixedViewBox!);
      expect(await stationary.boundingBox()).toEqual(originalBox);
    };
    await dragTo(173);
    await expect(editor.getByLabel("Layout x", { exact: true })).toHaveValue(
      "170",
    );
    await dragTo(183.25, true);
    expect(
      Number(await editor.getByLabel("Layout x", { exact: true }).inputValue()),
    ).toBeCloseTo(183.25, 0);
    await dragTo(82);
    await expect(editor.getByLabel("Layout x", { exact: true })).toHaveValue(
      "80",
    );
    expect(dialogs).toBe(0);
    await editor.screenshot({
      path: testInfo.outputPath("floor-draft-grid-and-borders.png"),
    });
    await save();
    await page.reload();
    expect(
      (await readMap(page, building)).features!.find(
        (item) => item.id === first.id,
      )!.x,
    ).toBe(80);
  } finally {
    await page.close();
  }
});

test("M2-04: visual legend, filters, tooltips, detail popup and axe accessibility", async ({
  browser,
}, testInfo) => {
  const page = await browser.newPage({ baseURL: fixtureOrigin().origin });
  try {
    await page.goto(`/map?buildingId=${building}`);
    await expect(page).toHaveURL(/\/sign-in\?next=map/);
    await signIn(page, "mihai");
    await expect(
      page.getByRole("heading", { name: "Floor map", exact: true }),
    ).toBeVisible();
    const map = await readMap(page, building);
    const floor = map.floors.find((candidate) => candidate.number === 1)!;
    await tabTo(page, ".map-controls select");
    const floorSelect = page.getByRole("combobox", {
      name: "Floor",
      exact: true,
    });
    await expect(floorSelect).toBeFocused();
    await floorSelect.press("Home");
    for (let index = 0; index <= map.floors.indexOf(floor); index++)
      await floorSelect.press("ArrowDown");
    await floorSelect.press("Enter");
    await expect(page.locator("svg.floor-map")).toHaveCount(1);
    const floorMap = page.getByRole("group", {
      name: `${floor.name} unit layout`,
    });
    const legend = page.getByRole("complementary", { name: "Map legend" });
    await expect(legend.getByRole("listitem")).toHaveCount(5);
    await expect(legend.locator(".map-legend-swatch")).toHaveCount(5);
    const legendLayout = await legend.evaluate((element) => ({
      width: element.getBoundingClientRect().width,
      entries: [...element.querySelectorAll("li")].map((item) => ({
        x: item.getBoundingClientRect().x,
        y: item.getBoundingClientRect().y,
      })),
    }));
    const mapWidth = await floorMap.evaluate(
      (element) => element.getBoundingClientRect().width,
    );
    expect(legendLayout.width).toBeGreaterThanOrEqual(mapWidth * 0.95);
    expect(
      Math.abs(legendLayout.entries[0].y - legendLayout.entries[4].y),
    ).toBeLessThan(2);
    expect(legendLayout.entries[4].x).toBeGreaterThan(
      legendLayout.entries[0].x,
    );
    const bounds = await floorMap.getAttribute("viewBox");
    await tabTo(page, ".map-controls label:nth-child(2) select");
    const status = page.getByRole("combobox", { name: "Status", exact: true });
    await expect(status).toBeFocused();
    await status.press("Home");
    for (let index = 0; index < 4; index++) await status.press("ArrowDown");
    await status.press("Enter");
    const normalIds = new Set(
      map.unitStatuses
        .filter((item) => item.operationalState === "Normal")
        .map((item) => item.unitId),
    );
    const normalUnits = map.units.filter(
      (unit) => unit.floorId === floor.id && normalIds.has(unit.id),
    );
    await expect(floorMap.getByRole("link")).toHaveCount(normalUnits.length);
    expect(normalUnits.length).toBeGreaterThan(0);
    await expect(floorMap).toHaveAttribute("viewBox", bounds!);
    await tabTo(page, "svg.floor-map [data-unit-id] a");
    const first = floorMap.getByRole("link").first();
    await expect(first).toBeFocused();
    await expect(page.getByRole("tooltip")).toBeVisible();
    await expect(first).toHaveAttribute(
      "aria-describedby",
      (await page.getByRole("tooltip").getAttribute("id")) as string,
    );
    expect(normalUnits.length).toBeGreaterThan(1);
    const second = floorMap.getByRole("link").nth(1);
    await second.hover();
    await first.press("Tab");
    await expect(second).toBeFocused();
    await second.press("Shift+Tab");
    await expect(first).toBeFocused();
    await expect(first).toHaveAttribute(
      "aria-describedby",
      (await page.getByRole("tooltip").getAttribute("id")) as string,
    );
    await page.keyboard.press("Escape");
    await expect(page.getByRole("tooltip")).toHaveCount(0);
    await first.hover();
    await expect(page.getByRole("tooltip")).toBeVisible();
    const unitBounds = await first.boundingBox();
    expect(unitBounds).not.toBeNull();
    const pointer = {
      x: unitBounds!.x + unitBounds!.width / 2,
      y: unitBounds!.y + unitBounds!.height / 2,
    };
    await page.mouse.move(pointer.x, pointer.y);
    const tooltip = page.getByRole("tooltip");
    for (const label of ["Area:", "Status:", "Maintenance:", "Type:"]) {
      await expect(
        tooltip
          .locator("strong")
          .filter({ hasText: new RegExp(`^${label}$`, "i") }),
      ).toHaveCount(1);
    }
    await expect(tooltip).toHaveCSS("position", "fixed");
    const tooltipBounds = await tooltip.boundingBox();
    expect(tooltipBounds).not.toBeNull();
    expect(tooltipBounds!.x).toBeGreaterThanOrEqual(0);
    expect(tooltipBounds!.y).toBeGreaterThanOrEqual(0);
    expect(tooltipBounds!.x + tooltipBounds!.width).toBeLessThanOrEqual(
      page.viewportSize()!.width,
    );
    expect(tooltipBounds!.y + tooltipBounds!.height).toBeLessThanOrEqual(
      page.viewportSize()!.height,
    );
    expect(Math.abs(tooltipBounds!.x - pointer.x)).toBeLessThanOrEqual(
      tooltipBounds!.width + 14,
    );
    expect(await first.boundingBox()).toEqual(unitBounds);
    await page.getByRole("tooltip").hover();
    await expect(page.getByRole("tooltip")).toBeVisible();
    await page.keyboard.press("Escape");
    await status.selectOption("All");
    await expect(floorMap.getByRole("link")).toHaveCount(
      map.units.filter((unit) => unit.floorId === floor.id).length,
    );
    await page.addScriptTag({
      path: resolveDependency.resolve("axe-core/axe.min.js"),
    });
    const audit = await page.evaluate(async () => {
      const result = await window.axe.run(document, {
        runOnly: {
          type: "tag",
          values: ["wcag2a", "wcag2aa", "wcag21aa", "wcag22aa"],
        },
      });
      return {
        violations: result.violations.map((item) => ({
          id: item.id,
          impact: item.impact,
          nodes: item.nodes.map((node) => node.target),
        })),
        passes: result.passes.length,
        incomplete: result.incomplete.map((item) => ({
          id: item.id,
          impact: item.impact,
          nodes: item.nodes.map((node) => ({
            target: node.target,
            summary: node.failureSummary,
          })),
        })),
      };
    });
    await testInfo.attach("map-axe-audit", {
      body: JSON.stringify(audit, null, 2),
      contentType: "application/json",
    });
    expect(audit.violations).toEqual([]);
    await testInfo.attach("interactive-floor-map", {
      body: await page.screenshot({ fullPage: true }),
      contentType: "image/png",
    });
    await status.selectOption("Normal");
    const mapUrl = page.url();
    await first.press("Enter");
    const dialog = page.getByRole("dialog", {
      name: `${normalUnits[0].isCommonSpace ? "Common area" : "Unit"} ${normalUnits[0].number}`,
      exact: true,
    });
    await expect(dialog).toBeVisible();
    await expect(page).toHaveURL(mapUrl);
    await expect(dialog.getByRole("heading")).toBeFocused();
    const closeDetails = dialog.getByRole("button", {
      name: "Close unit details",
    });
    const fullDetails = dialog.getByRole("link", {
      name: "Open full unit details",
    });
    await page.keyboard.press("Tab");
    await expect(closeDetails).toBeFocused();
    await page.keyboard.press("Tab");
    await expect(fullDetails).toBeFocused();
    await page.keyboard.press("Tab");
    await expect(closeDetails).toBeFocused();
    await page.keyboard.press("Shift+Tab");
    await expect(fullDetails).toBeFocused();
    await page.keyboard.press("Shift+Tab");
    await expect(closeDetails).toBeFocused();
    const dialogAudit = await page.evaluate(async () => {
      const result = await window.axe.run(document, {
        runOnly: {
          type: "tag",
          values: ["wcag2a", "wcag2aa", "wcag21aa", "wcag22aa"],
        },
      });
      return result.violations.map((item) => ({
        id: item.id,
        impact: item.impact,
      }));
    });
    expect(dialogAudit).toEqual([]);
    await testInfo.attach("popup-axe-audit", {
      body: JSON.stringify(dialogAudit),
      contentType: "application/json",
    });
    await testInfo.attach("unit-detail-popup", {
      body: await page.screenshot({ fullPage: true }),
      contentType: "image/png",
    });
    await page.keyboard.press("Escape");
    await expect(dialog).toHaveCount(0);
    await expect(first).toBeFocused();
    await expect(status).toHaveValue("Normal");
    await expect(floorSelect).toHaveValue(floor.id);
    await first.click();
    await expect(dialog).toBeVisible();
    await dialog.getByRole("button", { name: "Close unit details" }).click();
    await expect(dialog).toHaveCount(0);
    await first.click();
    await expect(dialog).toBeVisible();
    await page.mouse.click(2, 2);
    await expect(dialog).toHaveCount(0);
    await expect(first).toBeFocused();
    await expect(
      page.getByRole("heading", { name: "Floor map", exact: true }),
    ).toBeVisible();
    await tabTo(page, 'select[aria-label="Selected building"]');
    const buildingSelect = page.getByRole("combobox", {
      name: "Selected building",
    });
    await buildingSelect.press("End");
    await buildingSelect.press("Enter");
    const other = await readMap(page, otherBuilding);
    await expect(page.locator("svg.floor-map a")).toHaveCount(
      other.units.length,
    );
    await page.locator("svg.floor-map a").first().click();
    await expect(page.getByRole("dialog")).toBeVisible();
    await expect(
      page
        .getByRole("dialog")
        .locator("dt")
        .filter({ hasText: /^Building$/ })
        .locator("+ dd"),
    ).toHaveText(
      (await buildingSelect.locator("option:checked").textContent()) || "",
    );
  } finally {
    await page.close();
  }
});

test("M2-04: SQL layout and status edits change the interactive map after reload", async ({
  browser,
}) => {
  const page = await browser.newPage({ baseURL: fixtureOrigin().origin });
  try {
    await page.goto("/sign-in");
    await signIn(page, "mihai");
    const baseline = await readMap(page, building);
    const normalIds = new Set(
      baseline.unitStatuses
        .filter((status) => status.operationalState === "Normal")
        .map((status) => status.unitId),
    );
    const unit = baseline.units.find(
      (candidate) => !candidate.isCommonSpace && normalIds.has(candidate.id),
    )!;
    expect(unit).toBeDefined();
    await page.goto(`/properties?buildingId=${building}`);
    await page
      .getByRole("combobox", { name: "Unit to edit", exact: true })
      .selectOption(unit.id);
    const layout = page.getByRole("form", { name: "Edit unit and layout" });
    await layout
      .getByLabel("Updated map x", { exact: true })
      .fill(String(unit.x + 0.125));
    const geometrySaved = page.waitForResponse(
      (response) =>
        response.url().endsWith(`/units/${unit.id}`) &&
        response.request().method() === "PUT",
    );
    await layout.getByRole("button", { name: "Save", exact: true }).click();
    expect((await geometrySaved).status()).toBe(200);
    const availability = page.getByRole("form", {
      name: "Set unit availability",
    });
    await availability.getByLabel("Unavailable", { exact: true }).check();
    await availability
      .getByLabel("Unavailability reason")
      .fill("Synthetic map verification");
    const statusSaved = page.waitForResponse(
      (response) =>
        response.url().endsWith(`/units/${unit.id}/availability`) &&
        response.request().method() === "PUT",
    );
    await availability
      .getByRole("button", { name: "Save", exact: true })
      .click();
    expect((await statusSaved).status()).toBe(200);
    await page.goto(`/map?buildingId=${building}`);
    await page.reload();
    const link = page.locator(`svg.floor-map a[href^="/map/${unit.id}?"]`);
    await expect(link).toContainText("Unavailable");
    await expect(link.locator("rect")).toHaveAttribute(
      "x",
      String(unit.x + 0.125),
    );
    await expect(link.locator("rect")).toHaveAttribute("fill", "#f3a5a5");
    const persisted = await readMap(page, building);
    expect(
      persisted.units.find((candidate) => candidate.id === unit.id)?.x,
    ).toBe(unit.x + 0.125);
    expect(
      persisted.unitStatuses.find((status) => status.unitId === unit.id)
        ?.operationalState,
    ).toBe("Unavailable");
  } finally {
    await page.close();
  }
});

test("M2-04: detail sign-in return, scoped not-found, privacy, and denied building access", async ({
  browser,
}) => {
  const page = await browser.newPage({ baseURL: fixtureOrigin().origin });
  try {
    await page.goto("/sign-in");
    await signIn(page, "mihai");
    const map = await readMap(page, building);
    const unit = map.units.find((candidate) => !candidate.isCommonSpace)!;
    const destination = `/map/${unit.id}?buildingId=${building}`;
    await page.getByRole("button", { name: "Sign out" }).click();
    await expect(page.getByRole("form", { name: "Sign in" })).toBeVisible();
    await page.goto(destination);
    await expect(page).toHaveURL(new RegExp(`unit=${unit.id}`));
    await signIn(page, "ana");
    await expect(page).toHaveURL(`${fixtureOrigin().origin}${destination}`);
    await expect(
      page.getByRole("heading", { name: `Unit ${unit.number}`, exact: true }),
    ).toBeVisible();
    await expect(
      page
        .locator("dt")
        .filter({ hasText: /^Occupancy$/ })
        .locator("+ dd"),
    ).toHaveText("Not shared");
    await page.goto(
      `/map/ffffffff-ffff-ffff-ffff-ffffffffffff?buildingId=${building}`,
    );
    await expect(
      page.getByRole("heading", { name: /not found/i }),
    ).toBeVisible();
    const invalid = await page.goto(`/map/not-a-unit?buildingId=${building}`);
    expect(invalid?.status()).toBe(404);
    await expect(
      page.getByRole("heading", { name: /not found/i }),
    ).toBeVisible();
    expect(
      await page.evaluate(
        async (id) => (await fetch(`/api/v1/buildings/${id}/map`)).status,
        otherBuilding,
      ),
    ).toBe(404);
    await page.goto(`/map?buildingId=${building}`);
    await expect(
      page.getByRole("option", { name: "Occupied", exact: true }),
    ).toHaveCount(0);
    await expect(
      page.getByRole("option", { name: "Vacant", exact: true }),
    ).toHaveCount(0);
    await expect(
      page
        .getByRole("complementary", { name: "Map legend" })
        .getByText("Occupied", { exact: true }),
    ).toHaveCount(0);
    await page.setViewportSize({ width: 360, height: 800 });
    expect(
      await page.evaluate(() => document.documentElement.scrollWidth),
    ).toBeLessThanOrEqual(360);
    await page.locator(`svg.floor-map a[href*="${unit.id}"]`).click();
    const popup = page.getByRole("dialog", {
      name: `Unit ${unit.number}`,
      exact: true,
    });
    await expect(popup).toBeVisible();
    await expect(
      popup
        .locator("dt")
        .filter({ hasText: /^Occupancy$/ })
        .locator("+ dd"),
    ).toHaveText("Not shared");
    expect(
      await popup.evaluate(
        (element) => element.scrollWidth <= element.clientWidth,
      ),
    ).toBe(true);
    await popup.getByRole("button", { name: "Close unit details" }).click();
    await page.getByRole("button", { name: "Sign out" }).click();
    await expect(page.getByRole("form", { name: "Sign in" })).toBeVisible();
    await page.goto(destination);
    await signIn(page, "ioana");
    await expect(
      page.getByRole("heading", { name: `Unit ${unit.number}`, exact: true }),
    ).toBeVisible();
    await expect(
      page
        .locator("dt")
        .filter({ hasText: /^Occupancy$/ })
        .locator("+ dd"),
    ).toHaveText("Not shared");
  } finally {
    await page.close();
  }
});
