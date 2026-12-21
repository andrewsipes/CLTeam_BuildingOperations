import { expect, test, type Page } from "@playwright/test";
import type { BuildingMap, Unit } from "../src/types";

function coordinates({ x, y, width, height }: Unit) {
  return { x, y, width, height };
}

async function readMap(page: Page, buildingId: string): Promise<BuildingMap> {
  return page.evaluate(async (id) => {
    const response = await fetch(`/api/v1/buildings/${id}/map`, {
      cache: "no-store",
    });
    if (!response.ok) throw new Error(`Map read failed: ${response.status}`);
    return response.json();
  }, buildingId);
}

async function openEditor(page: Page, buildingId: string, unit: Unit) {
  await page.goto(`/properties?buildingId=${buildingId}`);
  const selector = page.getByRole("combobox", {
    name: "Unit to edit",
    exact: true,
  });
  await expect(
    selector.getByRole("option", {
      name: `${unit.number}${unit.isCommonSpace ? " (shared)" : ""}`,
      exact: true,
    }),
  ).toHaveCount(1);
  await selector.selectOption(unit.id);
  return page.getByRole("form", { name: "Edit unit and layout" });
}

async function saveGeometry(
  page: Page,
  buildingId: string,
  unit: Unit,
  resizable: boolean,
) {
  const form = await openEditor(page, buildingId, unit);
  for (const key of ["x", "y", "width", "height"] as const) {
    if (!resizable && (key === "width" || key === "height")) continue;
    await form
      .getByLabel(`Updated map ${key}`, { exact: true })
      .fill(String(unit[key]));
  }
  for (const key of ["width", "height"] as const)
    await expect(
      form.getByLabel(`Updated map ${key}`, { exact: true }),
    ).toHaveJSProperty("readOnly", !resizable);
  const saved = page.waitForResponse(
    (response) =>
      response
        .url()
        .endsWith(`/api/v1/buildings/${buildingId}/units/${unit.id}`) &&
      response.request().method() === "PUT",
  );
  await form.getByRole("button", { name: "Save", exact: true }).click();
  expect((await saved).status()).toBe(200);
}

async function verifySvg(page: Page, map: BuildingMap) {
  await expect(page.locator("svg.floor-map")).toHaveCount(map.floors.length);
  for (const floor of map.floors) {
    const svg = page.getByRole("img", {
      name: `${floor.name} unit layout`,
      exact: true,
    });
    const units = map.units.filter((unit) => unit.floorId === floor.id);
    await expect(svg.locator("[data-unit-id] > rect")).toHaveCount(
      units.length,
    );
    for (const unit of units) {
      const rect = svg.locator(`[data-unit-id="${unit.id}"] > rect`);
      for (const key of ["x", "y", "width", "height"] as const)
        await expect(rect).toHaveAttribute(key, String(unit[key]));
    }
    const objects = [
      ...units,
      ...(map.features || []).filter((feature) => feature.floorId === floor.id),
    ];
    const width = Math.max(
      400,
      ...objects.map((unit) => unit.x + unit.width + 10),
    );
    const height = Math.max(
      100,
      ...objects.map((unit) => unit.y + unit.height + 10),
    );
    await expect(svg).toHaveAttribute("viewBox", `0 0 ${width} ${height}`);
  }
}

test("M2-03: distinct SQL-backed floor layouts render and unit/common-area edits survive reload", async ({
  browser,
}, testInfo) => {
  const { SIGNATURE_BASE_URL, DEMO_PASSWORD } = process.env;
  if (!SIGNATURE_BASE_URL || !DEMO_PASSWORD)
    throw new Error("Disposable localhost origin and demo password required.");
  const origin = new URL(SIGNATURE_BASE_URL);
  if (origin.protocol !== "http:" || origin.hostname !== "localhost")
    throw new Error("Run only against a disposable localhost fixture.");
  const page = await browser.newPage({ baseURL: origin.origin });
  try {
    await page.goto("/sign-in");
    const login = page.getByRole("form", { name: "Sign in" });
    await login.getByLabel("Username").fill("mihai");
    await login.getByLabel("Password").fill(DEMO_PASSWORD);
    await login.getByRole("button", { name: "Sign in" }).press("Enter");
    await expect(
      page.getByRole("navigation", { name: "Main navigation" }),
    ).toBeVisible();
    const layouts: unknown[] = [];
    for (const [name, id] of [
      ["aurora", "53000000-0000-0000-0000-000000000001"],
      ["cedar", "53000000-0000-0000-0000-000000000002"],
    ]) {
      const map = await readMap(page, id);
      expect(map.floors).toHaveLength(8);
      expect(map.units.filter((unit) => !unit.isCommonSpace)).toHaveLength(30);
      expect(map.units.filter((unit) => unit.isCommonSpace)).toHaveLength(4);
      layouts.push(
        [...map.floors]
          .sort((a, b) => a.number - b.number)
          .map((floor) => ({
            level: floor.number,
            shapes: map.units
              .filter((unit) => unit.floorId === floor.id)
              .sort((a, b) => a.number.localeCompare(b.number))
              .map(({ number, x, y, width, height, isCommonSpace }) => ({
                number,
                x,
                y,
                width,
                height,
                isCommonSpace,
              })),
          })),
      );
      await page.goto(`/properties?buildingId=${id}`);
      await verifySvg(page, map);
      await page
        .getByRole("img", { name: "Floor 1 unit layout", exact: true })
        .screenshot({ path: testInfo.outputPath(`${name}-floor-1.png`) });
      if (name !== "cedar") continue;
      for (const [number, resizable] of [
        ["1A", true],
        ["Basement", true],
        ["Elevator", false],
        ["Stairs", false],
      ] as const) {
        const unit = map.units.find((candidate) => candidate.number === number);
        expect(unit).toBeDefined();
        if (!unit)
          throw new Error("Required synthetic layout shape is missing.");
        const edited = {
          ...unit,
          x: unit.x + 0.125,
          y: unit.y + 0.0625,
          width: resizable ? unit.width - 0.25 : unit.width,
          height: resizable ? unit.height - 0.125 : unit.height,
        };
        try {
          await saveGeometry(page, id, edited, resizable);
          await page.reload();
          const persisted = await readMap(page, id);
          expect(
            persisted.units.find((candidate) => candidate.id === unit.id),
          ).toMatchObject({
            ...coordinates(edited),
            floorId: unit.floorId,
            isCommonSpace: unit.isCommonSpace,
          });
          await verifySvg(page, persisted);
          const form = await openEditor(page, id, edited);
          for (const key of ["x", "y", "width", "height"] as const)
            await expect(
              form.getByLabel(`Updated map ${key}`, { exact: true }),
            ).toHaveValue(String(edited[key]));
        } finally {
          await saveGeometry(page, id, unit, resizable);
          const restored = await readMap(page, id);
          expect(
            restored.units.find((candidate) => candidate.id === unit.id),
          ).toMatchObject(coordinates(unit));
        }
      }
    }
    expect(layouts[0]).not.toEqual(layouts[1]);
  } finally {
    await page.close();
  }
});
