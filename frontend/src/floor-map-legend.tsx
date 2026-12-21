import React from 'react';
import type { UnitStatus } from './types';

export function operationLabel(state?: UnitStatus['operationalState']) {
  return state === 'UnderMaintenance' ? 'Under maintenance' : state === 'OpenIssue' ? 'Open issue' : state || 'Status unavailable';
}

const appearances = {
  unavailable: { color: '#f3a5a5', label: 'Unavailable', description: 'Not available for use' },
  maintenance: { color: '#a9cbea', label: 'Under maintenance', description: 'Maintenance in progress' },
  issue: { color: '#f5be72', label: 'Open issue', description: 'An issue needs attention' },
  occupied: { color: '#a7d8c4', label: 'Occupied', description: 'Normal operation' },
  neutral: { color: '#e1e6eb', label: 'No highlighted status', description: 'Check the unit label for its status' },
};

export function mapAppearance(isCommonSpace: boolean, status: UnitStatus | undefined, showOccupancy: boolean) {
  if (status?.operationalState === 'Unavailable') return appearances.unavailable;
  if (status?.operationalState === 'UnderMaintenance') return appearances.maintenance;
  if (status?.operationalState === 'OpenIssue') return appearances.issue;
  if (showOccupancy && !isCommonSpace && status?.operationalState === 'Normal' && status.occupancy === 'Occupied') return appearances.occupied;
  return appearances.neutral;
}

export function FloorMapLegend({ showOccupancy, embedded = false }: { showOccupancy: boolean; embedded?: boolean }) {
  const Heading = embedded ? 'h4' : 'h3';
  return <aside className="map-legend" aria-label="Map legend">
    <Heading>Map legend</Heading>
    <ul className="map-legend-items">
      {Object.entries(appearances).filter(([key]) => showOccupancy || key !== 'occupied').map(([key, appearance]) =>
        <li key={key}>
          <span className="map-legend-swatch" style={{ backgroundColor: appearance.color }} aria-hidden="true" />
          <span><strong>{appearance.label}</strong><span className="map-legend-description">{appearance.description}</span></span>
        </li>)}
    </ul>
    <p className="map-legend-note">When states overlap: Unavailable takes priority, then Under maintenance, then Open issue.
      {' '}Repair states reflect work visible to your role. Missing status data is labelled Status unavailable, not Normal.</p>
  </aside>;
}
