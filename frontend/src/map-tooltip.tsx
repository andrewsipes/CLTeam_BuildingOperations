import React, { useLayoutEffect, useRef } from 'react';
import { createPortal } from 'react-dom';
import { operationLabel } from './floor-map-legend';
import type { Unit, UnitStatus } from './types';

export function UnitTooltipFields({ unit, status, showOccupancy }: {
  unit: Unit; status?: UnitStatus; showOccupancy: boolean;
}) {
  return <div className="map-tooltip-fields">
    <div><strong>{unit.isCommonSpace ? 'Common area:' : 'Unit:'}</strong> {unit.number || 'New unit'}</div>
    <div><strong>Area:</strong> {unit.area > 0 ? `${unit.area} m²` : 'Not recorded'}</div>
    <div><strong>Status:</strong> {unit.isCommonSpace ? 'Not applicable' :
      !showOccupancy ? 'Not shared' : status?.occupancy || 'Unknown'}</div>
    <div><strong>Maintenance:</strong> {status ? operationLabel(status.operationalState) : 'Unknown'}</div>
    <div><strong>Type:</strong> {unit.isCommonSpace ? 'Common area' : unit.type || 'Not recorded'}</div>
  </div>;
}

export function positionTooltip(element: HTMLDivElement | null, point: { x: number; y: number }) {
  if (!element) return;
  const { width, height } = element.getBoundingClientRect();
  const left = point.x + 14 + width > window.innerWidth - 8 ? point.x - width - 14 : point.x + 14;
  const top = point.y + 14 + height > window.innerHeight - 8 ? point.y - height - 14 : point.y + 14;
  element.style.left = `${Math.max(8, Math.min(left, window.innerWidth - width - 8))}px`;
  element.style.top = `${Math.max(8, Math.min(top, window.innerHeight - height - 8))}px`;
}

export function MapObjectTooltip({ id, point, children, onEnter, onLeave }: {
  id: string; point: { x: number; y: number }; children: React.ReactNode;
  onEnter: () => void; onLeave: () => void;
}) {
  const element = useRef<HTMLDivElement>(null);
  useLayoutEffect(() => { positionTooltip(element.current, point); }, [point, children]);
  return createPortal(<div ref={element} id={id} role="tooltip" className="map-tooltip"
    onMouseEnter={onEnter} onMouseLeave={onLeave}>{children}</div>, document.body);
}
