import type { LayoutFeatureKind, Unit } from './types';

export const fixedLayoutSize = { width: 90, height: 80 };
export const hasFixedFeatureSize = (kind: LayoutFeatureKind) => kind === 'Stairwell' || kind === 'Elevator';
export const hasFixedUnitSize = (unit: Pick<Unit, 'number' | 'isCommonSpace'>) =>
  unit.isCommonSpace && ['stairs', 'stairwell', 'stairs / stairwell', 'elevator'].includes(unit.number.trim().toLowerCase());
export const featureKindLabel = (kind: LayoutFeatureKind) => kind === 'Stairwell' ? 'Stairs' : kind;
export const featureLabel = (label: string) =>
  ['stairwell', 'stairs / stairwell'].includes(label.trim().toLowerCase()) ? 'Stairs' : label;
