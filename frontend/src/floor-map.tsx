import React, { useEffect, useId, useLayoutEffect, useRef, useState } from 'react';
import { createPortal } from 'react-dom';
import { BuildingMap, Unit, UnitStatus } from './types';
import { FloorMapLegend, mapAppearance, operationLabel } from './floor-map-legend';
import { UnitDetailDialog } from './unit-detail';
import { LayoutFeatureDrawing } from './layout-feature';
import { positionTooltip } from './map-tooltip';
export { operationLabel } from './floor-map-legend';

export function unitHref(buildingId: string, unitId: string) {
  return `/map/${encodeURIComponent(unitId)}?${new URLSearchParams({ buildingId })}`;
}

export function unitDescription(unit: Unit, status?: UnitStatus) {
  return `${unit.isCommonSpace ? 'Common area' : status?.occupancy || 'Occupancy not shared'}; ${operationLabel(status?.operationalState)}`;
}

function fitMapLabel(element: SVGTextElement | null, width: number) {
  if (!element || typeof element.getComputedTextLength !== 'function') return;
  element.removeAttribute('textLength');
  const available = Math.max(1, width - 8);
  if (element.getComputedTextLength() > available) element.setAttribute('textLength', String(available));
}

export function FloorMapUnitDrawing({ unit, status, showOccupancy }: {
  unit: Unit; status?: UnitStatus; showOccupancy: boolean;
}) {
  const { color } = mapAppearance(unit.isCommonSpace, status, showOccupancy);
  return <>
    <rect x={unit.x} y={unit.y} width={unit.width} height={unit.height} rx="4" fill={color} />
    <text x={unit.x + unit.width / 2} y={unit.y + unit.height / 2} textAnchor="middle" dominantBaseline="middle"
      lengthAdjust="spacingAndGlyphs" ref={element => fitMapLabel(element, unit.width)}>{unit.number}</text>
    <text className="unit-operation" x={unit.x + unit.width / 2} y={unit.y + unit.height / 2 + 17}
      textAnchor="middle" lengthAdjust="spacingAndGlyphs" ref={element => fitMapLabel(element, unit.width)}>
      {operationLabel(status?.operationalState)}{!unit.isCommonSpace && status?.operationalState === 'Normal' && status.occupancy === 'Occupied' ? ' / Occupied' : ''}
    </text>
  </>;
}

type LayoutEditing = {
  floorId: string; pending: boolean; onFloorChange: (value: string) => boolean;
  controls: React.ReactNode; renderFloor: (floor: BuildingMap['floors'][number]) => React.ReactNode;
};

export function FloorMap({ map, inventory = false, embedded = false, buildingName, toolbar, layoutEditing, onFloorSelect }: {
  map: BuildingMap; inventory?: boolean; embedded?: boolean; buildingName?: string;
  toolbar?: React.ReactNode; layoutEditing?: LayoutEditing;
  onFloorSelect?: (value: string) => void;
}) {
  const interactive = !embedded && !inventory;
  const [floorId, setFloorId] = useState('');
  const [filter, setFilter] = useState('All');
  const [hoveredId, setHoveredId] = useState<string>();
  const [focusedId, setFocusedId] = useState<string>();
  const [tooltipSource, setTooltipSource] = useState<'focus' | 'hover'>('focus');
  const [dismissedId, setDismissedId] = useState<string>();
  const [selectedId, setSelectedId] = useState<string>();
  const opener = useRef<HTMLElement | SVGElement>(null);
  const mapSection = useRef<HTMLElement>(null);
  const tooltip = useRef<HTMLDivElement>(null);
  const tooltipPoint = useRef({ x: 0, y: 0 });
  const focusedLink = useRef<HTMLElement | SVGElement>(null);
  const hideTimer = useRef<ReturnType<typeof setTimeout> | undefined>(undefined);
  const selectedUnit = interactive && !layoutEditing ? map.units.find(unit => unit.id === selectedId) : undefined;
  if (selectedId && !selectedUnit) setSelectedId(undefined);
  if (layoutEditing && floorId !== layoutEditing.floorId) setFloorId(layoutEditing.floorId);
  const tooltipId = useId();
  const selectedFloor = layoutEditing?.floorId ?? (interactive && map.floors.some(floor => floor.id === floorId) ? floorId : '');
  const selectedFilter = layoutEditing || !interactive || (map.occupiedUnitIds === null && ['Occupied', 'Vacant'].includes(filter)) ? 'All' : filter;
  const statusById = new Map(map.unitStatuses.map(status => [status.unitId, status]));
  const visibleUnits = map.units.filter(unit => {
    const status = statusById.get(unit.id);
    return (!selectedFloor || unit.floorId === selectedFloor) &&
      (selectedFilter === 'All' ||
        (selectedFilter === 'Unknown' ? !status :
          ['Occupied', 'Vacant'].includes(selectedFilter) ? !unit.isCommonSpace && status?.occupancy === selectedFilter :
            status?.operationalState === selectedFilter));
  });
  const activeId = tooltipSource === 'hover' ? hoveredId || focusedId : focusedId || hoveredId;
  const focusOwnsTooltip = !!focusedId && (tooltipSource === 'focus' || !hoveredId);
  const tooltipUnit = activeId !== dismissedId ? visibleUnits.find(unit => unit.id === activeId) : undefined;
  function keepTooltip() { clearTimeout(hideTimer.current); }
  function leaveTooltip() {
    keepTooltip();
    hideTimer.current = setTimeout(() => setHoveredId(undefined), 150);
  }
  useLayoutEffect(() => { positionTooltip(tooltip.current, tooltipPoint.current); }, [tooltipUnit, selectedUnit, tooltipSource]);
  useEffect(() => {
    function dismissOnScroll(event: Event) {
      if (event.target instanceof Node && tooltip.current?.contains(event.target)) return;
      if (focusOwnsTooltip && focusedLink.current) {
        const bounds = focusedLink.current.getBoundingClientRect();
        tooltipPoint.current = { x: bounds.left + bounds.width / 2, y: bounds.bottom };
        positionTooltip(tooltip.current, tooltipPoint.current);
        return;
      }
      setDismissedId(activeId);
    }
    function reposition() { positionTooltip(tooltip.current, tooltipPoint.current); }
    window.addEventListener('scroll', dismissOnScroll, true);
    window.addEventListener('resize', reposition);
    return () => {
      window.removeEventListener('scroll', dismissOnScroll, true);
      window.removeEventListener('resize', reposition);
      clearTimeout(hideTimer.current);
    };
  }, [activeId, focusOwnsTooltip]);
  return <section ref={mapSection} id={layoutEditing ? 'floor-layout-editor' : undefined}
    aria-label={layoutEditing ? 'Floor layout editor' : undefined}
    tabIndex={interactive ? -1 : undefined} className={embedded ? 'dashboard-map' : interactive ? 'card interactive-floor-map' : 'card'} onKeyDown={event => {
    if (event.key === 'Escape' && !selectedUnit) setDismissedId(activeId);
  }}>
    {!embedded && <h2>Building map</h2>}
    <FloorMapLegend showOccupancy={map.occupiedUnitIds !== null} embedded={embedded} />
    {interactive && map.floors.length > 0 && <>
      <div className="map-controls">
        <label>Floor<select value={selectedFloor} disabled={layoutEditing?.pending} onChange={event => {
          if (layoutEditing && !layoutEditing.onFloorChange(event.target.value)) return;
          setFloorId(event.target.value);
          onFloorSelect?.(event.target.value);
        }}>
          {!layoutEditing && <option value="">All floors</option>}
          {map.floors.map(floor => <option key={floor.id} value={floor.id}>{floor.name}</option>)}
        </select></label>
        <label>Status<select value={selectedFilter} disabled={!!layoutEditing} onChange={event => setFilter(event.target.value)}>
          <option value="All">All statuses</option>
          {(['Unavailable', 'UnderMaintenance', 'OpenIssue', 'Normal'] as const).map(state =>
            <option key={state} value={state}>{operationLabel(state)}</option>)}
          {map.occupiedUnitIds !== null && <><option value="Occupied">Occupied</option><option value="Vacant">Vacant</option></>}
          <option value="Unknown">Status unavailable</option>
        </select></label>
        {toolbar}
      </div>
      {!layoutEditing && <p>Tab to a unit or common area and press Enter to open its details popup. Escape dismisses the popup or tooltip.</p>}
      <p role="status">{visibleUnits.length} units and common areas shown.</p>
    </>}
    {layoutEditing?.controls}
    {map.floors.length === 0 && <p>No floors configured.</p>}
    {map.floors.filter(floor => !selectedFloor || floor.id === selectedFloor).map(floor => {
      const layoutUnits = map.units.filter(unit => unit.floorId === floor.id);
      const units = visibleUnits.filter(unit => unit.floorId === floor.id);
      const features = (map.features || []).filter(feature => feature.floorId === floor.id);
      const shapes = [...layoutUnits, ...features];
      const width = Math.max(400, ...shapes.map(shape => shape.x + shape.width + 10));
      const height = Math.max(100, ...shapes.map(shape => shape.y + shape.height + 10));
      return <div className="map-floor" key={floor.id} onMouseLeave={leaveTooltip}>
        {embedded ? <h4>{floor.name}</h4> : <h3>{floor.name}</h3>}
        {units.length === 0 && <p>{layoutUnits.length === 0 ? 'No units configured on this floor.' : 'No units match the selected status.'}</p>}
        {layoutEditing ? layoutEditing.renderFloor(floor) : <svg className="floor-map" viewBox={`0 0 ${width} ${height}`}
          role={interactive ? 'group' : 'img'} aria-label={`${floor.name} unit layout`}>
          {features.filter(feature => feature.kind === 'Corridor' || feature.kind === 'Wall').map(feature =>
            <LayoutFeatureDrawing key={feature.id} feature={feature} />)}
          {units.map(unit => {
            const status = statusById.get(unit.id);
            const label = unitDescription(unit, status);
            const drawing = <FloorMapUnitDrawing unit={unit} status={status} showOccupancy={map.occupiedUnitIds !== null} />;
            return <g key={unit.id} data-unit-id={unit.id}>
              {!interactive && <title>{unit.number}: {label}</title>}
              {interactive ? <a href={unitHref(unit.buildingId, unit.id)} tabIndex={0}
                aria-haspopup="dialog"
                aria-label={`${floor.name}, ${unit.number}: ${label}`}
                aria-describedby={!selectedUnit && tooltipUnit?.id === unit.id ? tooltipId : undefined}
                onClick={event => {
                  if (event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
                  event.preventDefault();
                  opener.current = event.currentTarget;
                  setSelectedId(unit.id);
                  setDismissedId(activeId);
                }}
                onMouseEnter={event => {
                  keepTooltip(); tooltipPoint.current = { x: event.clientX, y: event.clientY };
                  setHoveredId(unit.id); setTooltipSource('hover'); setDismissedId(undefined);
                }}
                onMouseMove={event => {
                  if (tooltipSource !== 'hover') return;
                  tooltipPoint.current = { x: event.clientX, y: event.clientY };
                  positionTooltip(tooltip.current, tooltipPoint.current);
                }}
                onMouseLeave={leaveTooltip}
                onFocus={event => {
                  focusedLink.current = event.currentTarget;
                  const bounds = event.currentTarget.getBoundingClientRect();
                  tooltipPoint.current = { x: bounds.left + bounds.width / 2, y: bounds.bottom };
                  setFocusedId(unit.id); setTooltipSource('focus'); setDismissedId(undefined);
                }}
                onBlur={() => { focusedLink.current = null; setFocusedId(undefined); }}>{drawing}</a> : drawing}
            </g>;
          })}
          {features.filter(feature => feature.kind !== 'Corridor' && feature.kind !== 'Wall').map(feature =>
            <LayoutFeatureDrawing key={feature.id} feature={feature} />)}
        </svg>}
      </div>;
    })}
    {interactive && !layoutEditing && !selectedUnit && tooltipUnit && createPortal(
      <div ref={tooltip} role="tooltip" id={tooltipId} className="map-tooltip" onMouseEnter={keepTooltip} onMouseLeave={leaveTooltip}>
        <strong>{tooltipUnit.number}</strong>: {unitDescription(tooltipUnit, statusById.get(tooltipUnit.id))}.
        {' '}Area: {tooltipUnit.area} m². Type: {tooltipUnit.isCommonSpace ? 'Common area' : tooltipUnit.type || 'Not recorded'}.
      </div>, document.body)}
    {inventory && map.units.length > 0 && <div className="table-scroll"><table><thead><tr>
      <th>Unit or common area</th><th>Area (m²)</th><th>Type</th><th>Rooms</th><th>Floor</th><th>Occupancy</th><th>Operation</th>
    </tr></thead><tbody>{map.units.map(unit => <tr key={unit.id}><td>{unit.number}</td><td>{unit.area}</td>
      <td>{unit.isCommonSpace ? 'Common area' : unit.type || 'Not recorded'}</td>
      <td>{unit.isCommonSpace ? 'Not applicable' : unit.rooms ?? 'Not recorded'}</td>
      <td>{map.floors.find(floor => floor.id === unit.floorId)?.name || 'Not recorded'}</td>
      <td>{unit.isCommonSpace ? 'Not applicable' : statusById.get(unit.id)?.occupancy || 'Not shared'}</td>
      <td>{operationLabel(statusById.get(unit.id)?.operationalState)}</td></tr>)}</tbody></table></div>}
    {selectedUnit && <UnitDetailDialog key={selectedUnit.id} map={map} unit={selectedUnit} buildingName={buildingName}
      opener={opener} fallback={mapSection} onClose={() => setSelectedId(undefined)} />}
  </section>;
}
