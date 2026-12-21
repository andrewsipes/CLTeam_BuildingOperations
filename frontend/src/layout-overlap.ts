import type { Unit } from "./types";

type Geometry = Pick<Unit, "x" | "y" | "width" | "height">;
export const layoutOverlapMessage =
  "Layout overlaps another object on this floor. Move or resize it before saving. Edges may touch.";

export function layoutOverlaps(
  candidate: Geometry,
  others: readonly Geometry[],
) {
  const fixed = (value: number) => Math.round(value * 10000);
  const x = fixed(candidate.x),
    y = fixed(candidate.y);
  const right = x + fixed(candidate.width),
    bottom = y + fixed(candidate.height);
  return others.some(
    (other) =>
      fixed(other.x) < right &&
      fixed(other.x) + fixed(other.width) > x &&
      fixed(other.y) < bottom &&
      fixed(other.y) + fixed(other.height) > y,
  );
}
