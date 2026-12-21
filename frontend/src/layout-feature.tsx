import React from 'react';
import type { LayoutFeature } from './types';
import { featureKindLabel, featureLabel } from './layout-kind';

export function LayoutFeatureDrawing({ feature, interactive = false }: { feature: LayoutFeature; interactive?: boolean }) {
  const { x, y, width, height, kind, quarterTurns } = feature;
  const label = featureLabel(feature.label);
  return <g data-feature-id={feature.id} role="img" aria-label={`${label} (${featureKindLabel(kind)})`} pointerEvents={interactive ? undefined : 'none'}>
    <title>{label} ({featureKindLabel(kind)})</title>
    <rect x={x} y={y} width={width} height={height}
      fill={kind === 'Wall' ? '#536775' : kind === 'Corridor' ? '#f2f4f7' : '#e1e6eb'}
      stroke="#536775" strokeWidth={kind === 'Corridor' ? .5 : 1} />
    {(kind === 'Stairwell' || kind === 'Elevator') && <svg x={x} y={y} width={width} height={height}
      viewBox="0 0 100 100" preserveAspectRatio="none" aria-hidden="true">
      <g transform={`rotate(${quarterTurns * 90} 50 50)`} fill="none" stroke="#536775" strokeWidth="2"
        vectorEffect="non-scaling-stroke">
        {kind === 'Stairwell' ? <path d="M15 20H85M15 30H85M15 40H85M15 50H85M15 60H85M15 70H85" /> :
            <path d="M20 15H80V70H20ZM20 15L80 70M80 15L20 70" />}
      </g>
    </svg>}
    {kind !== 'Wall' && <text x={x + width / 2}
      y={kind === 'Corridor' ? y + height / 2 : y + height * .88}
      textAnchor="middle" dominantBaseline="middle" style={{ fontSize: kind === 'Corridor' ? 10 : 9 }}
      lengthAdjust="spacingAndGlyphs" textLength={label.length * 5 > width - 6 ? Math.max(1, width - 6) : undefined}>{label}</text>}
  </g>;
}
