import { layoutOverlaps } from "./layout-overlap";

const rectangle = { x: 10, y: 20, width: 30, height: 40 };

test.each([
  { x: 10, y: 20, width: 30, height: 40 },
  { x: 15, y: 25, width: 1, height: 1 },
  { x: 0, y: 0, width: 100, height: 100 },
  { x: 39.9999, y: 59.9999, width: 10, height: 10 },
])(
  "detects positive-area overlap, including containment and a minimal decimal intersection",
  (candidate) => {
    expect(layoutOverlaps(candidate, [rectangle])).toBe(true);
  },
);

test.each([
  { x: 40, y: 20, width: 30, height: 40 },
  { x: 10, y: 60, width: 30, height: 40 },
  { x: 40, y: 60, width: 30, height: 40 },
  { x: 100, y: 20, width: 30, height: 40 },
])("allows touching edges, corners and separated objects", (candidate) => {
  expect(layoutOverlaps(candidate, [rectangle])).toBe(false);
});

test("decimal edge contact uses the database scale rather than floating-point addition", () => {
  expect(
    layoutOverlaps({ x: 0.3, y: 0, width: 0.1, height: 1 }, [
      { x: 0.1, y: 0, width: 0.2, height: 1 },
    ]),
  ).toBe(false);
});
