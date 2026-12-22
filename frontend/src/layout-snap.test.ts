import { snapLayout } from './layout-snap';

const rectangle = { x: 0, y: 0, width: 20, height: 20 };
test('grid snapping works in each axis, while Alt bypass preserves exact coordinates', () => {
  expect(snapLayout({ ...rectangle, x: 23.125, y: 36.2 }, [], 6)).toMatchObject({ x: 20, y: 40 });
  expect(snapLayout({ ...rectangle, x: 23.125, y: 36.2 }, [], 6, true)).toMatchObject({ x: 23.125, y: 36.2 });
});
test('a closer object edge wins over the grid, including right/bottom edge contact', () => {
  const other = { ...rectangle, x: 55, y: 75 };
  expect(snapLayout({ ...rectangle, x: 33, y: 53 }, [other], 6)).toMatchObject({ x: 35, y: 55 });
});
test('objects outside the screen-space tolerance do not magnetize distant moves', () => {
  expect(snapLayout({ ...rectangle, x: 24, y: 44 }, [], 2)).toMatchObject({ x: 24, y: 44 });
});
test('snap bypass still clamps coordinate limits and rounds to database precision', () => {
  expect(snapLayout({ ...rectangle, x: -5, y: 1000002 }, [], 6, true)).toMatchObject({ x: 0, y: 1000000 });
  expect(snapLayout({ ...rectangle, x: 1.123456, y: 0 }, [], 6, true).x).toBe(1.1235);
});
