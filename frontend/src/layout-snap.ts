import type { Unit } from './types';

export type LayoutGeometry = Pick<Unit, 'x' | 'y' | 'width' | 'height'>;
export const layoutGridSize = 10;

const clamp = (value: number) =>
  Math.round(Math.max(0, Math.min(1000000, value)) * 10000) / 10000;

export function snapLayout(
  geometry: LayoutGeometry,
  others: LayoutGeometry[],
  tolerance: number,
  bypass = false,
) {
  function axis(position: number, size: number, edges: number[]) {
    if (bypass) return clamp(position);
    let best = Math.round(position / layoutGridSize) * layoutGridSize;
    let distance = Math.min(tolerance, Math.abs(best - position));
    if (Math.abs(best - position) > tolerance) best = position;
    for (const edge of edges) {
      for (const candidate of [edge, edge - size]) {
        const delta = Math.abs(candidate - position);
        if (candidate >= 0 && candidate <= 1000000 && delta <= distance) {
          best = candidate;
          distance = delta;
        }
      }
    }
    return clamp(best);
  }
  return {
    ...geometry,
    x: axis(geometry.x, geometry.width, [0, ...others.flatMap(o => [o.x, o.x + o.width])]),
    y: axis(geometry.y, geometry.height, [0, ...others.flatMap(o => [o.y, o.y + o.height])]),
  };
}
