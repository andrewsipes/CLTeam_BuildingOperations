import React, { useEffect, useId, useLayoutEffect, useRef, useState } from 'react';
import { readsBuilding, useApplication } from './context';
import { LayoutFeatureDrawing } from './layout-feature';
import { MapObjectTooltip } from './map-tooltip';
import { FloorMap, FloorMapUnitDrawing } from './floor-map';
import { post, put, remove } from './workspace-api';
import { ActionForm, ErrorMessage, Field } from './ui';
import type { BuildingMap, LayoutFeature, LayoutFeatureKind, Unit } from './types';

const kinds: LayoutFeatureKind[] = ['Stairwell', 'Elevator', 'Corridor', 'Wall'];
type Geometry = Pick<Unit, 'x' | 'y' | 'width' | 'height'>;
type Selection = { unit: Unit; feature?: never } | { feature: LayoutFeature; unit?: never };
function bounds(item: Geometry): Geometry { return { x: item.x, y: item.y, width: item.width, height: item.height }; }

function LayoutObject({ value, name, describedBy, disabled, selected = false, className, onHover, onFocus, onMove, onLeave, onBlur, onChoose, children }: {
  value: string; name: string; describedBy?: string; disabled: boolean; selected?: boolean; className?: string;
  onHover: (value: string, point: { x: number; y: number }) => void; onMove: (value: string, point: { x: number; y: number }) => void;
  onFocus: (value: string, point: { x: number; y: number }) => void;
  onLeave: () => void; onBlur: () => void;
  onChoose: (value: string) => void; children: React.ReactNode;
}) {
  return <g data-layout-object={value} data-selected-layout-object={selected ? 'true' : undefined}
    role="button" tabIndex={disabled ? -1 : 0} aria-label={name} aria-describedby={describedBy} className={className}
    onMouseEnter={event => onHover(value, { x: event.clientX, y: event.clientY })}
    onMouseMove={event => onMove(value, { x: event.clientX, y: event.clientY })}
    onMouseLeave={onLeave} onBlur={onBlur} onClick={() => { if (!disabled) onChoose(value); }}
    onFocus={event => {
      const rect = event.currentTarget.getBoundingClientRect();
      onFocus(value, { x: rect.left + rect.width / 2, y: rect.bottom });
    }}>{children}</g>;
}

export function FloorLayoutEditor({ map, buildingName }: { map: BuildingMap; buildingName?: string }) {
  const { profile, buildingId } = useApplication();
  const [floorId, setFloorId] = useState(map.floors.find(floor => floor.number === 1)?.id || map.floors[0]?.id || '');
  const [selection, setSelection] = useState('');
  const [dirty, setDirty] = useState(false);
  const [pending, setPending] = useState(false);
  const [editing, setEditing] = useState(false);
  const canEditLayout = !!buildingId && readsBuilding(profile, buildingId);
  const selectedFloor = map.floors.some(floor => floor.id === floorId) ? floorId : map.floors[0]?.id || '';
  const units = map.units.filter(unit => unit.floorId === selectedFloor);
  const features = (map.features || []).filter(feature => feature.floorId === selectedFloor);
  const unit = units.find(item => `unit:${item.id}` === selection);
  const feature = features.find(item => `feature:${item.id}` === selection);
  const selected: Selection | undefined = unit ? { unit } : feature ? { feature } : undefined;
  function choose(action: () => void) {
    if (pending || (dirty && !window.confirm('Discard unsaved layout changes?'))) return false;
    setDirty(false); action();
    return true;
  }
  return <FloorMap map={map} buildingName={buildingName} onFloorSelect={setFloorId}
    toolbar={canEditLayout && <button type="button" disabled={pending || !selectedFloor} aria-pressed={editing}
      onClick={() => choose(() => { setEditing(!editing); setSelection(''); })}>
      {editing ? 'Finish editing layout' : 'Edit floor layout'}
    </button>}
    layoutEditing={canEditLayout && editing ? {
      floorId: selectedFloor, pending,
      onFloorChange: value => choose(() => { setFloorId(value); setSelection(''); }),
      controls: <>
      <p>Editing the selected floor map. All objects are shown; status filtering resumes when editing finishes.
        Saved changes are shared with all authorized viewers. Structural features do not change billing or occupancy.</p>
      <Field label="Layout object"><select disabled={pending} value={selected ? selection : ''} onChange={event => choose(() => setSelection(event.target.value))}>
        <option value="">Add a structural feature</option>
        {units.map(item => <option key={item.id} value={`unit:${item.id}`}>{item.number}{item.isCommonSpace ? ' (common area)' : ' (unit)'}</option>)}
        {features.map(item => <option key={item.id} value={`feature:${item.id}`}>{item.label} ({item.kind})</option>)}
      </select></Field>
      </>,
      renderFloor: floor => <LayoutPlacement key={floor.id}
        units={units} features={features} floorId={floor.id} selected={selected} map={map} onDirty={setDirty}
        onPending={setPending} onSaved={setSelection} onChoose={value => choose(() => setSelection(value))} />
    } : undefined} />;
}

function LayoutPlacement({ units, features, floorId, selected, map, onDirty, onChoose, onPending, onSaved }: {
  units: Unit[]; features: LayoutFeature[]; floorId: string; selected?: Selection;
  map: BuildingMap;
  onDirty: (dirty: boolean) => void; onChoose: (value: string) => boolean;
  onPending: (pending: boolean) => void; onSaved: (value: string) => void;
}) {
  const { api, buildingId, refresh } = useApplication();
  const original = selected?.unit || selected?.feature;
  const [geometry, setGeometry] = useState<Geometry>(bounds(original || { x: 0, y: 0, width: 60, height: 40 }));
  const [label, setLabel] = useState(selected?.feature?.label || '');
  const [kind, setKind] = useState<LayoutFeatureKind>(selected?.feature?.kind || 'Corridor');
  const [quarterTurns, setQuarterTurns] = useState(selected?.feature?.quarterTurns || 0);
  const [version, setVersion] = useState(original?.version);
  const [pending, setPending] = useState(false);
  const [notice, setNotice] = useState('');
  const [error, setError] = useState<unknown>();
  const [dragBounds, setDragBounds] = useState<{ width: number; height: number } | null>(null);
  const [selectedKey, setSelectedKey] = useState(original?.id || '');
  const [tooltipObject, setTooltipObject] = useState('');
  const [focusedObject, setFocusedObject] = useState('');
  const [focusPoint, setFocusPoint] = useState({ x: 0, y: 0 });
  const [tooltipPoint, setTooltipPoint] = useState({ x: 0, y: 0 });
  const [dismissedTooltip, setDismissedTooltip] = useState('');
  const tooltipId = useId();
  const hideTimer = useRef<ReturnType<typeof setTimeout> | undefined>(undefined);
  const busy = useRef(false);
  const suppressClick = useRef(false);
  const restoreObjectFocus = useRef('');
  const drag = useRef<{ pointerId: number; x: number; y: number; original: Geometry } | null>(null);
  function loadSelection(item?: Unit | LayoutFeature) {
    const feature = item && 'kind' in item ? item : undefined;
    setSelectedKey(item?.id || '');
    setGeometry(bounds(item || { x: 0, y: 0, width: 60, height: 40 }));
    setLabel(feature?.label || ''); setKind(feature?.kind || 'Corridor');
    setQuarterTurns(feature?.quarterTurns || 0); setVersion(item?.version);
    setNotice(''); setError(undefined);
  }
  // Keep the SVG mounted while selecting an object so pointer capture survives the first drag.
  if (selectedKey !== (original?.id || '')) {
    loadSelection(original);
  }
  useEffect(() => () => clearTimeout(hideTimer.current), []);
  useLayoutEffect(() => {
    const value = restoreObjectFocus.current;
    if (!value) return;
    restoreObjectFocus.current = '';
    document.querySelector<SVGElement>(`#floor-layout-editor [data-layout-object="${CSS.escape(value)}"]`)?.focus({ preventScroll: true });
  }, [selectedKey]);
  useEffect(() => {
    function dismiss(event: Event) {
      const tooltip = document.getElementById(tooltipId);
      if (event.target instanceof Node && tooltip?.contains(event.target)) return;
      const hit = document.elementFromPoint?.(tooltipPoint.x, tooltipPoint.y);
      if (hit?.closest('[data-layout-object]')?.getAttribute('data-layout-object') === tooltipObject) return;
      setTooltipObject('');
    }
    window.addEventListener('scroll', dismiss, true);
    window.addEventListener('resize', dismiss);
    return () => {
      window.removeEventListener('scroll', dismiss, true);
      window.removeEventListener('resize', dismiss);
    };
  }, [tooltipId, tooltipObject, tooltipPoint]);
  const extents = [...units, ...features, ...(original || label ? [geometry] : [])];
  const width = dragBounds?.width ?? Math.max(400, ...extents.map(item => item.x + item.width + 10));
  const height = dragBounds?.height ?? Math.max(100, ...extents.map(item => item.y + item.height + 10));
  const draft: LayoutFeature = { id: original?.id || 'draft', version: '', buildingId, floorId, kind,
    label: label || 'New feature', quarterTurns, ...geometry };
  const otherFeatures = features.filter(item => item.id !== original?.id);
  function keepTooltip() { clearTimeout(hideTimer.current); }
  function leaveTooltip() {
    keepTooltip(); hideTimer.current = setTimeout(() => {
      setTooltipObject(focusedObject);
      if (focusedObject) setTooltipPoint(focusPoint);
    }, 150);
  }
  function showTooltip(value: string, point: { x: number; y: number }) {
    keepTooltip(); setTooltipObject(value); setTooltipPoint(point); setDismissedTooltip('');
  }
  function moveTooltip(value: string, point: { x: number; y: number }) {
    keepTooltip(); setTooltipPoint(point);
    if (dismissedTooltip !== value) setTooltipObject(value);
  }
  function focusTooltip(value: string, point: { x: number; y: number }) {
    setFocusedObject(value); setFocusPoint(point); showTooltip(value, point);
  }
  function blurTooltip() { setFocusedObject(''); setTooltipObject(''); }
  function objectGeometry(value: string) {
    if (value === 'draft' || value === `unit:${selected?.unit?.id}` || value === `feature:${selected?.feature?.id}`) return geometry;
    return units.find(item => value === `unit:${item.id}`) || features.find(item => value === `feature:${item.id}`);
  }
  function chooseObject(value: string) {
    if (value === 'draft' || objectGeometry(value) === geometry) return true;
    const item = units.find(item => value === `unit:${item.id}`) || features.find(item => value === `feature:${item.id}`);
    if (!item || !onChoose(value)) return false;
    if (document.activeElement?.getAttribute('data-layout-object') === value) restoreObjectFocus.current = value;
    loadSelection(item);
    return true;
  }
  function chooseClicked(value: string) {
    if (suppressClick.current) { suppressClick.current = false; return; }
    if (!pending) chooseObject(value);
  }
  function describedBy(value: string) {
    return !dragBounds && tooltipObject === value && dismissedTooltip !== value ? tooltipId : undefined;
  }
  function drawFeature(item: LayoutFeature) {
    return <LayoutObject key={item.id} value={`feature:${item.id}`} name={`${item.label} (${item.kind})`}
      disabled={pending} describedBy={describedBy(`feature:${item.id}`)} onHover={showTooltip} onFocus={focusTooltip} onMove={moveTooltip} onLeave={leaveTooltip}
      onBlur={blurTooltip} onChoose={chooseClicked}><LayoutFeatureDrawing feature={item} interactive /></LayoutObject>;
  }
  function changeGeometry(next: Geometry) { setGeometry(next); onDirty(true); setNotice('Unsaved layout changes.'); }
  function point(event: React.PointerEvent<SVGSVGElement>) {
    const matrix = event.currentTarget.getScreenCTM();
    return matrix ? new DOMPoint(event.clientX, event.clientY).matrixTransform(matrix.inverse()) : null;
  }
  function startDrag(event: React.PointerEvent<SVGSVGElement>) {
    if (pending || event.button !== 0 || !(event.target instanceof Element)) return;
    const value = event.target.closest('[data-layout-object]')?.getAttribute('data-layout-object');
    if (!value) return;
    const item = objectGeometry(value); if (!item) return;
    const at = point(event); if (!at) return;
    suppressClick.current = false;
    if (!chooseObject(value)) { suppressClick.current = true; event.preventDefault(); return; }
    event.preventDefault();
    event.currentTarget.setPointerCapture(event.pointerId);
    setTooltipObject(''); keepTooltip();
    setDragBounds({ width, height });
    drag.current = { pointerId: event.pointerId, x: at.x, y: at.y, original: bounds(item) };
  }
  function endDrag() { drag.current = null; setDragBounds(null); }
  function moveDrag(event: React.PointerEvent<SVGSVGElement>) {
    const current = drag.current;
    if (!current || pending || event.pointerId !== current.pointerId) return;
    const at = point(event); if (!at) return;
    const round = (value: number) => Math.round(Math.max(0, Math.min(1000000, value)) * 10000) / 10000;
    changeGeometry({ ...current.original, x: round(current.original.x + at.x - current.x), y: round(current.original.y + at.y - current.y) });
  }
  function cancel() {
    if (pending) return;
    setGeometry(bounds(original || { x: 0, y: 0, width: 60, height: 40 }));
    setLabel(selected?.feature?.label || ''); setKind(selected?.feature?.kind || 'Corridor');
    setQuarterTurns(selected?.feature?.quarterTurns || 0); setVersion(original?.version);
    onDirty(false); setNotice('Unsaved changes discarded.'); setError(undefined);
  }
  const tooltipGeometry = objectGeometry(tooltipObject);
  const tooltipUnit = units.find(item => tooltipObject === `unit:${item.id}`);
  const tooltipFeature = tooltipObject === 'draft' || tooltipObject === `feature:${selected?.feature?.id}` ?
    draft : features.find(item => tooltipObject === `feature:${item.id}`);
  return <>
    <p>Drag any unit or structural feature directly to select and move it. Hover or Tab to an object for its details.
      Use arrow keys to move the focused object (Shift moves 10).
      Exact position and size can also be entered below. Nothing is saved until Save layout.</p>
    <svg className="floor-map layout-editor-preview" viewBox={`0 0 ${width} ${height}`}
      role="group" aria-label="Layout placement preview" tabIndex={0} onPointerDown={startDrag} onPointerMove={moveDrag}
      onPointerUp={endDrag} onLostPointerCapture={endDrag}
      onPointerCancel={() => { if (drag.current) changeGeometry(drag.current.original); endDrag(); }}
      onMouseLeave={leaveTooltip}
      onFocus={event => {
        if (event.target !== event.currentTarget) return;
        const rect = event.currentTarget.getBoundingClientRect();
        focusTooltip(selected?.unit ? `unit:${selected.unit.id}` : selected?.feature ? `feature:${selected.feature.id}` : 'draft',
          { x: rect.left + rect.width / 2, y: rect.bottom });
      }}
      onBlur={event => { if (!event.currentTarget.contains(event.relatedTarget as Node | null)) blurTooltip(); }}
      onKeyDown={event => {
        if (event.key === 'Escape') { setDismissedTooltip(tooltipObject); return; }
        const value = event.target instanceof Element ? event.target.closest('[data-layout-object]')?.getAttribute('data-layout-object') : null;
        if (!pending && value && ['Enter', ' '].includes(event.key)) {
          event.preventDefault(); chooseObject(value); return;
        }
        if (pending || !['ArrowLeft', 'ArrowRight', 'ArrowUp', 'ArrowDown'].includes(event.key)) return;
        const item = value ? objectGeometry(value) : geometry;
        if (!item || (value && !chooseObject(value))) return;
        event.preventDefault(); const step = event.shiftKey ? 10 : 1;
        changeGeometry({ ...bounds(item),
          x: Math.max(0, Math.min(1000000, item.x + (event.key === 'ArrowLeft' ? -step : event.key === 'ArrowRight' ? step : 0))),
          y: Math.max(0, Math.min(1000000, item.y + (event.key === 'ArrowUp' ? -step : event.key === 'ArrowDown' ? step : 0))) });
      }}>
      {otherFeatures.filter(item => item.kind === 'Corridor' || item.kind === 'Wall').map(drawFeature)}
      {units.map(item => {
        const bounds = item.id === original?.id ? geometry : item;
        return <LayoutObject key={item.id} value={`unit:${item.id}`} selected={item.id === original?.id}
          name={`${item.number} (${item.isCommonSpace ? 'common area' : 'unit'})`} disabled={pending}
          describedBy={describedBy(`unit:${item.id}`)} onHover={showTooltip} onFocus={focusTooltip} onMove={moveTooltip} onLeave={leaveTooltip}
          onBlur={blurTooltip} onChoose={chooseClicked}>
          <FloorMapUnitDrawing unit={{ ...item, ...bounds }} status={map.unitStatuses.find(status => status.unitId === item.id)}
            showOccupancy={map.occupiedUnitIds !== null} />
        </LayoutObject>;
      })}
      {otherFeatures.filter(item => item.kind !== 'Corridor' && item.kind !== 'Wall').map(drawFeature)}
      {!selected?.unit && (selected?.feature || label) && <LayoutObject selected className="layout-selected-feature"
        value={selected?.feature ? `feature:${selected.feature.id}` : 'draft'} name={`${draft.label} (${draft.kind})`}
        describedBy={describedBy(selected?.feature ? `feature:${selected.feature.id}` : 'draft')} disabled={pending}
        onHover={showTooltip} onFocus={focusTooltip} onMove={moveTooltip} onLeave={leaveTooltip} onBlur={blurTooltip} onChoose={chooseClicked}>
        <LayoutFeatureDrawing feature={draft} interactive /></LayoutObject>}
    </svg>
    {!dragBounds && tooltipObject && dismissedTooltip !== tooltipObject && tooltipGeometry && <MapObjectTooltip
      id={tooltipId} point={tooltipPoint} onEnter={keepTooltip} onLeave={leaveTooltip}>
      <strong>{tooltipUnit?.number || tooltipFeature?.label}</strong>
      {` (${tooltipUnit ? tooltipUnit.isCommonSpace ? 'common area' : 'unit' : tooltipFeature?.kind})`}.
      {' '}Position: {tooltipGeometry.x}, {tooltipGeometry.y}.
      {' '}Size: {tooltipGeometry.width} × {tooltipGeometry.height}.
    </MapObjectTooltip>}
    <fieldset disabled={pending}><ActionForm title={selected?.unit ? `Position ${selected.unit.number}` : selected?.feature ? `Edit ${selected.feature.label}` : 'Add structural feature'}
      submit="Save layout" onSubmit={async () => {
        if (busy.current) throw new Error('A layout save is already in progress.');
        busy.current = true; setPending(true); onPending(true); setError(undefined);
        try {
          if (selected?.unit) {
            if (!version) throw new Error('Reload the saved object before editing its layout.');
            return await put(api, `/buildings/${buildingId}/units/${selected.unit.id}/layout`, { ...geometry, version });
          }
          if (selected?.feature) {
            if (!version) throw new Error('Reload the saved object before editing its layout.');
            return await put(api, `/buildings/${buildingId}/layout-features/${selected.feature.id}`,
              { ...geometry, floorId, kind, label, quarterTurns, version });
          }
          return await post(api, `/buildings/${buildingId}/layout-features`, { ...geometry, floorId, kind, label, quarterTurns });
        } finally { busy.current = false; setPending(false); onPending(false); }
      }} onSuccess={saved => {
        setVersion(saved.version); onDirty(false); setNotice('Layout saved for all map viewers.');
        if (!original) onSaved(`feature:${saved.id}`);
        refresh();
      }}>
      {!selected?.unit && <>
        <Field label="Feature kind"><select name="kind" value={kind} onChange={event => {
          const value = kinds.find(item => item === event.target.value);
          if (value) { setKind(value); onDirty(true); }
        }}>
          {kinds.map(value => <option key={value}>{value}</option>)}
        </select></Field>
        <Field label="Feature label"><input name="label" value={label} maxLength={100} required onChange={event => { setLabel(event.target.value); onDirty(true); }} /></Field>
        <Field label="Feature rotation"><select name="quarterTurns" value={quarterTurns} onChange={event => { setQuarterTurns(Number(event.target.value)); onDirty(true); }}>
          {[0, 1, 2, 3].map(value => <option key={value} value={value}>{value * 90} degrees</option>)}
        </select></Field>
      </>}
      <div className="inline-fields">{(['x', 'y', 'width', 'height'] as const).map((field, index) =>
        <Field key={field} label={`Layout ${field}`}><input name={field} type="number" step="0.0001" min={index < 2 ? 0 : .0001} max="1000000"
          required value={geometry[field]} onChange={event => changeGeometry({ ...geometry, [field]: Number(event.target.value) })} /></Field>)}</div>
      <button type="button" disabled={pending} onClick={cancel}>Cancel layout changes</button>
    </ActionForm></fieldset>
    <ErrorMessage error={error} />
    <p role="status">{notice}</p>
    {selected?.feature && <button type="button" className="danger" disabled={pending} onClick={async () => {
      if (busy.current || !window.confirm(`Remove ${selected.feature.label} from the map for all viewers? Units, leases and billing are not deleted.`)) return;
      if (!version) { setError(new Error('Reload the saved object before removing it.')); return; }
      busy.current = true; setPending(true); onPending(true); setError(undefined);
      try {
        await remove(api, `/buildings/${buildingId}/layout-features/${selected.feature.id}`, { version });
        onDirty(false); onSaved(''); refresh();
      } catch (failure) { setError(failure); }
      finally { busy.current = false; setPending(false); onPending(false); }
    }}>Remove layout feature {selected.feature.label}</button>}
  </>;
}
