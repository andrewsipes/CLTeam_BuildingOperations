import React, { useEffect, useId, useRef } from 'react';
import Link from 'next/link';
import { useApplication } from './context';
import { BuildingMap, Unit } from './types';
import { operationLabel } from './floor-map-legend';
import { workspaceUrl } from './workspace-navigation';
import { RouteStatus } from './route-status';

export function UnitDetail({ map, id }: { map: BuildingMap; id: string }) {
  const { buildingId, buildings } = useApplication();
  const unit = map.units.find(candidate => candidate.id.toLowerCase() === id.toLowerCase());
  if (!unit) return <><RouteStatus status={404} /><Link href={workspaceUrl('/map', buildingId)}>Back to floor map</Link></>;
  return <section className="card">
    <h1>{unit.isCommonSpace ? 'Common area' : 'Unit'} {unit.number}</h1>
    <UnitDetailFields map={map} unit={unit} buildingName={buildings.find(building => building.id === buildingId)?.name} />
    <Link href={workspaceUrl('/map', buildingId)}>Back to floor map</Link>
  </section>;
}

function UnitDetailFields({ map, unit, buildingName }: { map: BuildingMap; unit: Unit; buildingName?: string }) {
  const status = map.unitStatuses.find(candidate => candidate.unitId === unit.id);
  return <>
    <dl className="unit-details">
      <dt>Building</dt><dd>{buildingName || 'Not recorded'}</dd>
      <dt>Floor</dt><dd>{map.floors.find(floor => floor.id === unit.floorId)?.name || 'Not recorded'}</dd>
      <dt>Area (m²)</dt><dd>{unit.area}</dd>
      <dt>Type</dt><dd>{unit.isCommonSpace ? 'Common area' : unit.type || 'Not recorded'}</dd>
      <dt>Rooms</dt><dd>{unit.isCommonSpace ? 'Not applicable' : unit.rooms ?? 'Not recorded'}</dd>
      <dt>Occupancy</dt><dd>{unit.isCommonSpace ? 'Not applicable' : status?.occupancy || 'Not shared'}</dd>
      <dt>Operation</dt><dd>{operationLabel(status?.operationalState)}</dd>
    </dl>
    <p>Repair states reflect work visible to your role.</p>
  </>;
}

export function UnitDetailDialog({ map, unit, buildingName, opener, fallback, onClose }: {
  map: BuildingMap; unit: Unit; buildingName?: string; onClose: () => void;
  opener: React.RefObject<HTMLElement | SVGElement | null>; fallback: React.RefObject<HTMLElement | null>;
}) {
  const dialog = useRef<HTMLDialogElement>(null);
  const heading = useRef<HTMLHeadingElement>(null);
  const closeButton = useRef<HTMLButtonElement>(null);
  const backdropPressed = useRef(false);
  const titleId = useId();
  useEffect(() => {
    const element = dialog.current!;
    const trigger = opener.current;
    const fallbackTrigger = fallback.current;
    const overflow = document.body.style.overflow;
    element.showModal();
    heading.current?.focus();
    document.body.style.overflow = 'hidden';
    return () => {
      element.close();
      document.body.style.overflow = overflow;
      (trigger?.isConnected ? trigger : fallbackTrigger)?.focus();
    };
  }, [opener, fallback]);
  function isBackdrop(event: React.MouseEvent<HTMLDialogElement>) {
    const bounds = event.currentTarget.getBoundingClientRect();
    return event.target === event.currentTarget &&
      (event.clientX < bounds.left || event.clientX > bounds.right || event.clientY < bounds.top || event.clientY > bounds.bottom);
  }
  return <dialog ref={dialog} className="contact-dialog unit-detail-dialog" aria-labelledby={titleId}
    onCancel={event => { event.preventDefault(); onClose(); }}
    onMouseDown={event => { backdropPressed.current = isBackdrop(event); }}
    onClick={event => { if (backdropPressed.current && isBackdrop(event)) onClose(); backdropPressed.current = false; }}
    onKeyDown={event => {
      if (event.key === 'Tab') { event.preventDefault(); closeButton.current?.focus(); }
    }}>
    <div className="section-heading">
      <h2 ref={heading} id={titleId} tabIndex={-1}>{unit.isCommonSpace ? 'Common area' : 'Unit'} {unit.number}</h2>
      <button ref={closeButton} type="button" onClick={onClose} aria-label="Close unit details">Close</button>
    </div>
    <UnitDetailFields map={map} unit={unit} buildingName={buildingName} />
  </dialog>;
}
