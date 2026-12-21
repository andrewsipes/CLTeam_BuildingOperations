import React, { useEffect, useId, useRef, useState } from 'react';
import { readsBuilding, useApplication } from './context';
import { FloorMap, FloorMapUnitDrawing } from './floor-map';
import { LayoutFeatureDrawing } from './layout-feature';
import { layoutOverlaps, layoutOverlapMessage } from './layout-overlap';
import { layoutGridSize, snapLayout, type LayoutGeometry } from './layout-snap';
import { MapObjectTooltip, UnitTooltipFields } from './map-tooltip';
import { put } from './workspace-api';
import { ActionForm, Field } from './ui';
import { UnitAttributes } from './unit-form';
import { StructuralFeatureDialog, StructuralFeatureFields, type StructuralFeatureOptions } from './structural-feature-dialog';
import { RestoreUnitDialog } from './restore-unit-dialog';
import { featureKindLabel, fixedLayoutSize, hasFixedFeatureSize, hasFixedUnitSize } from './layout-kind';
import type { BuildingMap, LayoutFeature, Unit } from './types';

type Item = { key: string; unit: Unit; feature?: never } | { key: string; feature: LayoutFeature; unit?: never };
type Draft = {
  floorId: string; units: Unit[]; features: LayoutFeature[];
  baselineUnits: Unit[]; baselineFeatures: LayoutFeature[];
  changed: string[]; removed: LayoutFeature[]; removedUnits: Unit[]; restoredIds: string[]; selection: string;
};
const shape = (item: Item) => item.unit || item.feature;
const geometry = (item: LayoutGeometry): LayoutGeometry =>
  ({ x: item.x, y: item.y, width: item.width, height: item.height });
const entries = (draft: Draft): Item[] => [
  ...draft.units.map(unit => ({ key: `unit:${unit.id}`, unit })),
  ...draft.features.map(feature => ({ key: `feature:${feature.id}`, feature })),
];
function startFloor(map: BuildingMap, floorId: string): Draft {
  const units = map.units.filter(u => u.floorId === floorId);
  const features = (map.features || []).filter(f => f.floorId === floorId);
  return { floorId, units, features, baselineUnits: units, baselineFeatures: features,
    changed: [], removed: [], removedUnits: [], restoredIds: [], selection: '' };
}
function floorSize(items: LayoutGeometry[]) {
  return {
    width: Math.max(400, ...items.map(item => item.x + item.width + 10)),
    height: Math.max(100, ...items.map(item => item.y + item.height + 10)),
  };
}

export function FloorLayoutEditor({ map, buildingName }: { map: BuildingMap; buildingName?: string }) {
  const { api, profile, buildingId, refresh } = useApplication();
  const [floorId, setFloorId] = useState(map.floors.find(f => f.number === 1)?.id || map.floors[0]?.id || '');
  const [draft, setDraft] = useState<Draft | null>(null);
  const [savedMap, setSavedMap] = useState(map);
  const [sourceMap, setSourceMap] = useState(map);
  if (sourceMap !== map) {
    setSourceMap(map);
    setSavedMap(map);
    if (draft && draft.changed.length === 0 && draft.removed.length === 0 && draft.removedUnits.length === 0) {
      const next = startFloor(map, draft.floorId);
      setDraft({ ...next, selection: entries(next).some(item => item.key === draft.selection) ? draft.selection : '' });
    }
  }
  const [pending, setPending] = useState(false);
  const [addingFeature, setAddingFeature] = useState(false);
  const [restoringUnit, setRestoringUnit] = useState(false);
  const restoreUnitButton = useRef<HTMLButtonElement>(null);
  const addFeatureButton = useRef<HTMLButtonElement>(null);
  const [notice, setNotice] = useState('');
  const [snapping, setSnapping] = useState(true);
  const [viewport, setViewport] = useState(() => floorSize([]));
  const [dragging, setDragging] = useState(false);
  const [hover, setHover] = useState<{ key: string; point: { x: number; y: number } } | null>(null);
  const [dismissed, setDismissed] = useState('');
  const tooltipId = useId();
  const gridId = useId();
  const svg = useRef<SVGSVGElement>(null);
  const drag = useRef<{
    pointerId: number; key: string; original: LayoutGeometry; matrix: DOMMatrix;
    clientX: number; clientY: number; moved: boolean;
    changed: string[];
  } | null>(null);
  const busy = useRef(false);
  const hideTimer = useRef<ReturnType<typeof setTimeout> | undefined>(undefined);
  useEffect(() => () => clearTimeout(hideTimer.current), []);
  useEffect(() => {
    function dismiss() { setHover(null); }
    window.addEventListener('scroll', dismiss, true);
    window.addEventListener('resize', dismiss);
    return () => {
      window.removeEventListener('scroll', dismiss, true);
      window.removeEventListener('resize', dismiss);
    };
  }, []);
  const dirty = !!draft && (draft.changed.length > 0 || draft.removed.length > 0 || draft.removedUnits.length > 0);
  const canEdit = !!buildingId && readsBuilding(profile, buildingId);
  const items = draft ? entries(draft) : [];
  const selected = items.find(item => item.key === draft?.selection);
  const selectedShape = selected && shape(selected);
  const selectedFixedSize = selected?.feature ? hasFixedFeatureSize(selected.feature.kind) :
    selected?.unit ? hasFixedUnitSize(selected.unit) : false;
  const invalid = items.filter(item => draft?.changed.includes(item.key) &&
    layoutOverlaps(shape(item), items.filter(other => other.key !== item.key).map(shape)));
  const incomplete = items.some(item => draft?.changed.includes(item.key) && (
    item.unit ? !item.unit.version && (!item.unit.number.trim() || item.unit.number.length > 30 ||
      !(item.unit.area >= 0.0001 && item.unit.area <= 1000000) ||
      (!item.unit.isCommonSpace && (!item.unit.type || item.unit.rooms == null ||
        !Number.isInteger(item.unit.rooms) || item.unit.rooms < 0 || item.unit.rooms > 1000))) :
      !item.feature.label.trim() || item.feature.label.length > 100));
  const invalidGeometry = items.some(item => {
    const value = shape(item);
    return draft?.changed.includes(item.key) && (!Object.values(geometry(value)).every(Number.isFinite) ||
      value.x < 0 || value.y < 0 || value.width < 0.0001 || value.height < 0.0001 ||
      Object.values(geometry(value)).some(number => number > 1000000));
  });
  function confirmDiscard() {
    return !pending && (!dirty || window.confirm('Discard all unsaved floor layout changes?'));
  }
  function begin(floor: string) {
    const next = startFloor(savedMap, floor);
    setDraft(next);
    setViewport(floorSize(entries(next).map(shape)));
    setFloorId(floor);
    setHover(null);
    setNotice('');
  }
  function update(key: string, value: Partial<Unit & LayoutFeature>, mark = true) {
    setDraft(current => {
      if (!current) return current;
      return { ...current,
        units: current.units.map(unit => {
          if (key !== `unit:${unit.id}`) return unit;
          const next = { ...unit, ...value };
          return hasFixedUnitSize(next) ? { ...next, ...fixedLayoutSize } : next;
        }),
        features: current.features.map(feature => key === `feature:${feature.id}` ? { ...feature, ...value } : feature),
        changed: mark ? [...new Set([...current.changed, key])] : current.changed };
    });
    if (mark) setNotice('Unsaved floor layout changes.');
  }
  function choose(key: string) {
    if (pending) return;
    setDraft(current => current && ({ ...current, selection: key }));
  }
  function removeSelected() {
    if (!draft || !selected || pending || dragging) return;
    const value = shape(selected);
    if (value.version && !draft.restoredIds.includes(value.id) && !window.confirm(selected.unit ?
      `Remove unit ${selected.unit.number} from the layout and the rest of the active app when this floor layout is saved? Lease and other history will be kept. New work orders and assignments will be blocked until the original unit is restored. Active records and unissued lease billing must be resolved first.` :
      `Remove ${selected.feature.label || 'feature'} when this floor layout is saved? Units, leases and billing are not deleted.`)) return;
    setDraft({ ...draft, selection: '',
      units: selected.unit ? draft.units.filter(unit => unit.id !== selected.unit.id) : draft.units,
      features: selected.feature ? draft.features.filter(feature => feature.id !== selected.feature.id) : draft.features,
      changed: draft.changed.filter(key => key !== selected.key),
      removedUnits: selected.unit?.version && !draft.restoredIds.includes(selected.unit.id) ? [...draft.removedUnits, selected.unit] : draft.removedUnits,
      restoredIds: draft.restoredIds.filter(id => id !== value.id),
      removed: selected.feature?.version ? [...draft.removed, selected.feature] : draft.removed,
    });
    setHover(null);
    setNotice('Unsaved floor layout changes.');
  }
  function add(options: 'unit' | StructuralFeatureOptions) {
    if (!draft || pending) return;
    const id = crypto.randomUUID();
    const key = `${options === 'unit' ? 'unit' : 'feature'}:${id}`;
    // Start beside, rather than on top of, the current arrangement.
    const x = Math.ceil(Math.max(0, ...items.map(item => shape(item).x + shape(item).width + 10)) / layoutGridSize) * layoutGridSize;
    if (options === 'unit') {
      const unit: Unit = { id, version: '', buildingId, floorId: draft.floorId,
        number: '', area: 0, type: 'Apartment', rooms: 0, isCommonSpace: false,
        x, y: 0, width: 90, height: 90 };
      setDraft({ ...draft, units: [...draft.units, unit], selection: key, changed: [...draft.changed, key] });
    } else {
      const feature: LayoutFeature = { id, version: '', buildingId, floorId: draft.floorId,
        ...options, x, y: 0 };
      setDraft({ ...draft, features: [...draft.features, feature], selection: key, changed: [...draft.changed, key] });
    }
    setViewport(current => ({ width: Math.max(current.width, x + (options === 'unit' ? 90 : options.width) + 20),
      height: Math.max(current.height, (options === 'unit' ? 90 : options.height) + 20) }));
    setNotice(options === 'unit' ? 'Unsaved floor layout changes.' : 'Feature added to the draft. Drag the selected object into place, then Save layout.');
  }
  function startDrag(event: React.PointerEvent<SVGSVGElement>) {
    if (pending || drag.current || event.button !== 0 || !(event.target instanceof Element)) return;
    const key = event.target.closest('[data-layout-object]')?.getAttribute('data-layout-object');
    const item = items.find(item => item.key === key);
    const matrix = event.currentTarget.getScreenCTM();
    if (!item || !matrix) return;
    event.preventDefault();
    choose(item.key);
    event.currentTarget.setPointerCapture(event.pointerId);
    clearTimeout(hideTimer.current);
    setHover(null);
    setDragging(true);
    drag.current = { pointerId: event.pointerId, key: item.key, original: geometry(shape(item)),
      matrix: matrix.inverse(), clientX: event.clientX, clientY: event.clientY,
      moved: false, changed: draft!.changed };
  }
  function moveDrag(event: React.PointerEvent<SVGSVGElement>) {
    const current = drag.current;
    if (!current || pending || event.pointerId !== current.pointerId) return;
    const dx = event.clientX - current.clientX;
    const dy = event.clientY - current.clientY;
    if (!current.moved && Math.hypot(dx, dy) < 3) return;
    current.moved = true;
    // Freeze the gesture transform: selection, feedback and pointer release must not change its scale.
    const { a, b, c, d } = current.matrix;
    const next = { ...current.original, x: current.original.x + a * dx + c * dy,
      y: current.original.y + b * dx + d * dy };
    const tolerance = 6 * Math.max(Math.hypot(a, b), Math.hypot(c, d));
    update(current.key, snapLayout(next, items.filter(item => item.key !== current.key).map(shape),
      tolerance, !snapping || event.altKey));
  }
  function endDrag(event: React.PointerEvent<SVGSVGElement>, cancelled = false) {
    const current = drag.current;
    if (!current || current.pointerId !== event.pointerId) return;
    drag.current = null;
    if (cancelled) {
      update(current.key, current.original, false);
      setDraft(draft => draft && ({ ...draft, changed: current.changed }));
    }
    setDragging(false);
    if (event.currentTarget.hasPointerCapture?.(event.pointerId))
      event.currentTarget.releasePointerCapture(event.pointerId);
  }
  function tooltip(key: string, point: { x: number; y: number }) {
    if (drag.current) return;
    clearTimeout(hideTimer.current);
    setDismissed('');
    setHover({ key, point });
  }
  function leaveTooltip() {
    clearTimeout(hideTimer.current);
    hideTimer.current = setTimeout(() => setHover(null), 150);
  }
  function draw(item: Item) {
    const value = shape(item);
    const name = item.unit ? `${item.unit.number || 'New unit'} (${item.unit.isCommonSpace ? 'common area' : 'unit'})` :
      `${item.feature.label || 'New feature'} (${featureKindLabel(item.feature.kind)})`;
    return <g key={item.key} data-layout-object={item.key}
      data-selected-layout-object={draft?.selection === item.key ? 'true' : undefined}
      data-layout-invalid={invalid.some(other => other.key === item.key) ? 'true' : undefined}
      role="button" tabIndex={pending ? -1 : 0} aria-label={name}
      aria-describedby={!dragging && hover?.key === item.key && dismissed !== item.key ? tooltipId : undefined}
      onClick={() => choose(item.key)}
      onMouseEnter={event => tooltip(item.key, { x: event.clientX, y: event.clientY })}
      onMouseLeave={leaveTooltip}
      onFocus={event => {
        const rect = event.currentTarget.getBoundingClientRect();
        tooltip(item.key, { x: rect.left + rect.width / 2, y: rect.bottom });
      }}
      onBlur={() => setHover(null)}>
      {item.unit ? <FloorMapUnitDrawing unit={item.unit} status={map.unitStatuses.find(s => s.unitId === value.id)}
        showOccupancy={map.occupiedUnitIds !== null} /> :
        <LayoutFeatureDrawing feature={item.feature} interactive />}
    </g>;
  }
  async function save() {
    if (!draft || busy.current) throw new Error('A layout save is already in progress.');
    if (invalid.length) throw new Error(layoutOverlapMessage);
    if (incomplete || invalidGeometry) throw new Error('Complete the details and valid dimensions for every changed object.');
    if (!dirty) throw new Error('There are no floor layout changes to save.');
    busy.current = true;
    try {
      const units = draft.units.filter(unit => draft.changed.includes(`unit:${unit.id}`));
      const features = draft.features.filter(feature => draft.changed.includes(`feature:${feature.id}`));
      const result = await put(api, `/buildings/${buildingId}/floors/${draft.floorId}/layout`, {
        units: units.filter(unit => unit.version && !draft.restoredIds.includes(unit.id)).map(unit => ({ id: unit.id, layout: { ...geometry(unit), version: unit.version } })),
        restoredUnits: units.filter(unit => draft.restoredIds.includes(unit.id)).map(unit => ({ id: unit.id, layout: { ...geometry(unit), version: unit.version } })),
        features: features.filter(feature => feature.version).map(feature => ({ id: feature.id, layout: feature })),
        newUnits: units.filter(unit => !unit.version).map(unit => ({ id: unit.id, unit })),
        newFeatures: features.filter(feature => !feature.version).map(feature => ({ id: feature.id, feature })),
        removedFeatures: draft.removed.map(feature => ({ id: feature.id, version: feature.version })),
        removedUnits: draft.removedUnits.map(unit => ({ id: unit.id, version: unit.version })),
      });
      const nextUnits = draft.units.map(unit => result.units.find(saved => saved.id === unit.id) || unit);
      const nextFeatures = draft.features.map(feature => result.features.find(saved => saved.id === feature.id) || feature);
      const nextMap = { ...savedMap,
        units: [...savedMap.units.filter(u => u.floorId !== draft.floorId), ...nextUnits],
        features: [...(savedMap.features || []).filter(f => f.floorId !== draft.floorId), ...nextFeatures] };
      setSavedMap(nextMap);
      setDraft({ ...draft, units: nextUnits, features: nextFeatures,
        baselineUnits: nextUnits, baselineFeatures: nextFeatures, changed: [], removed: [], removedUnits: [], restoredIds: [] });
      setNotice('Floor layout saved for all map viewers.');
      refresh();
      return result;
    } finally { busy.current = false; }
  }
  const hoverItem = items.find(item => item.key === hover?.key);
  const displayMap = draft ? { ...savedMap,
    units: [...savedMap.units.filter(u => u.floorId !== draft.floorId), ...draft.units],
    features: [...(savedMap.features || []).filter(f => f.floorId !== draft.floorId), ...draft.features] } : savedMap;
  return <><FloorMap map={displayMap} buildingName={buildingName} onFloorSelect={setFloorId}
    toolbar={canEdit && <button type="button" aria-pressed={!!draft} disabled={pending || !floorId}
      onClick={() => { if (!confirmDiscard()) return; if (draft) { setDraft(null); setHover(null); } else begin(floorId); }}>
      {draft ? 'Finish editing layout' : 'Edit floor layout'}
    </button>}
    layoutEditing={canEdit && draft ? {
      floorId: draft.floorId, pending,
      onFloorChange: floor => { if (!confirmDiscard()) return false; begin(floor); return true; },
      controls: <>
        <p>Arrange the whole floor before saving. Switching objects keeps every edit. Only Save layout writes to the database.</p>
        <div className="layout-toolbar" role="group" aria-label="Layout toolbar">
          <div className="layout-toolbar-group" role="group" aria-label="Add objects">
          <button type="button" disabled={pending} onClick={() => add('unit')}>Add unit</button>
          <button ref={restoreUnitButton} type="button" disabled={pending} onClick={() => { setHover(null); setRestoringUnit(true); }}>Restore removed unit</button>
          <button ref={addFeatureButton} type="button" disabled={pending} onClick={() => { setHover(null); setAddingFeature(true); }}>Add structural feature</button>
          </div>
          <div className="layout-toolbar-group" role="group" aria-label="Delete objects">
            <button type="button" className="danger" disabled={pending || dragging || !selected?.unit}
              onClick={removeSelected}>Delete unit</button>
            <button type="button" className="danger" disabled={pending || dragging || !selected?.feature}
              onClick={removeSelected}>Remove layout feature</button>
          </div>
          <div className="layout-toolbar-group" role="group" aria-label="Canvas view">
            <button type="button" disabled={pending || dragging} onClick={() => setViewport(current => ({
              width: current.width * 1.25, height: current.height * 1.25,
            }))}>More canvas space</button>
            <button type="button" disabled={pending || dragging} onClick={() => setViewport(floorSize(items.map(shape)))}>Fit floor</button>
          </div>
          <label><input type="checkbox" disabled={pending} checked={snapping} onChange={event => setSnapping(event.target.checked)} />Snap to grid and edges</label>
          <label className="layout-object-picker">Layout object<select disabled={pending} value={draft.selection}
            onChange={event => choose(event.target.value)}>
            <option value="">Select an object</option>
            {items.map(item => <option key={item.key} value={item.key}>
              {item.unit ? item.unit.number || 'New unit' : `${item.feature.label || 'New feature'} (${featureKindLabel(item.feature.kind)})`}
              {draft.changed.includes(item.key) ? ' (unsaved)' : ''}
            </option>)}
          </select></label>
        </div>
        <p>10-unit grid. Drag to move; hold Alt to bypass snapping. Arrow keys move 1 unit, Shift moves 10. Exact fields do not snap.</p>
      </>,
      renderFloor: () => <>
        <svg ref={svg} className="floor-map layout-editor-preview" viewBox={`0 0 ${viewport.width} ${viewport.height}`}
          role="group" aria-label="Layout placement preview" tabIndex={0}
          onPointerDown={startDrag} onPointerMove={moveDrag} onPointerUp={endDrag}
          onPointerCancel={event => endDrag(event, true)} onLostPointerCapture={event => endDrag(event, true)}
          onKeyDown={event => {
            if (event.key === 'Escape') { setDismissed(hover?.key || ''); return; }
            if (pending || !(event.target instanceof Element)) return;
            const key = event.target.closest('[data-layout-object]')?.getAttribute('data-layout-object') || draft.selection;
            const item = items.find(item => item.key === key);
            if (!item) return;
            if (['Enter', ' '].includes(event.key)) { event.preventDefault(); choose(key); return; }
            if (!['ArrowLeft', 'ArrowRight', 'ArrowUp', 'ArrowDown'].includes(event.key)) return;
            event.preventDefault(); choose(key);
            const value = shape(item);
            const step = event.shiftKey ? 10 : 1;
            update(key, { x: Math.max(0, Math.min(1000000, value.x + (event.key === 'ArrowLeft' ? -step : event.key === 'ArrowRight' ? step : 0))),
              y: Math.max(0, Math.min(1000000, value.y + (event.key === 'ArrowUp' ? -step : event.key === 'ArrowDown' ? step : 0))) });
          }}>
          <defs><pattern id={gridId} width={layoutGridSize} height={layoutGridSize} patternUnits="userSpaceOnUse">
            <path d={`M ${layoutGridSize} 0 L 0 0 0 ${layoutGridSize}`} fill="none" stroke="#b5c5d3" strokeWidth="0.5" />
          </pattern></defs>
          <rect className="layout-grid" width={viewport.width} height={viewport.height} fill={`url(#${gridId})`} pointerEvents="none" />
          {[...items].sort((a, b) => {
            const layer = (item: Item) => item.unit ? 1 :
              ['Corridor', 'Wall'].includes(item.feature.kind) ? 0 : 2;
            return layer(a) - layer(b);
          }).map(draw)}
        </svg>
        {!dragging && hover && hoverItem && dismissed !== hover.key && <MapObjectTooltip id={tooltipId} point={hover.point}
          onEnter={() => clearTimeout(hideTimer.current)} onLeave={leaveTooltip}>
          {hoverItem.unit ? <UnitTooltipFields unit={hoverItem.unit}
            status={map.unitStatuses.find(status => status.unitId === hoverItem.unit.id)}
            showOccupancy={map.occupiedUnitIds !== null} /> :
            <div className="map-tooltip-fields">
              <div><strong>Feature:</strong> {hoverItem.feature.label || 'New feature'}</div>
              <div><strong>Type:</strong> {featureKindLabel(hoverItem.feature.kind)}</div>
            </div>}
          <div><strong>Position:</strong> {shape(hoverItem).x}, {shape(hoverItem).y}</div>
          <div><strong>Size:</strong> {shape(hoverItem).width} × {shape(hoverItem).height}</div>
        </MapObjectTooltip>}
        <div className="layout-feedback" role="status" aria-live="polite">
          {invalid.length ? <span className="error">{layoutOverlapMessage}</span> :
            incomplete || invalidGeometry ? <span className="error">Complete the details and valid dimensions for every unsaved object before saving.</span> :
            <span>{draft.changed.length + draft.removed.length + draft.removedUnits.length} unsaved object changes. {notice}</span>}
        </div>
        <fieldset disabled={pending}>
          <ActionForm title="Floor layout" submit="Save layout"
            onPendingChange={setPending}
            submitDisabled={!dirty || invalid.length > 0 || incomplete || invalidGeometry || dragging} onSubmit={save}>
            {selected && selectedShape ? <>
              <h4>{selected.unit ? `Position ${selected.unit.number || 'new unit'}` : `Edit ${selected.feature.label || 'new feature'}`}</h4>
              {selected.unit && !selected.unit.version && <>
                <Field label="Unit number or common-area label" errorKey="number"><input name="number" maxLength={30}
                  required value={selected.unit.number} onChange={event => update(selected.key, { number: event.target.value })} /></Field>
                <UnitAttributes value={selected.unit} onChange={value => update(selected.key, value)} />
                <Field label="Area (m²)" errorKey="area"><input name="area" type="number" min="0.0001" step="0.0001" max="1000000"
                  required value={selected.unit.area || ''} onChange={event => update(selected.key, { area: Number(event.target.value) })} /></Field>
              </>}
              {selected.feature && <StructuralFeatureFields value={selected.feature} onChange={value => update(selected.key, value)} />}
              {selectedFixedSize && <p>Fixed size: 90 × 80 layout units. You can move this object, but not resize it.</p>}
              <div className="inline-fields">{(['x', 'y', 'width', 'height'] as const).filter(field =>
                !selectedFixedSize || field === 'x' || field === 'y').map((field, index) =>
                <Field key={field} label={`Layout ${field}`}><input name={field} type="number" step="0.0001"
                  min={index < 2 ? 0 : 0.0001} max="1000000" required value={selectedShape[field]}
                  onChange={event => update(selected.key, { [field]: Number(event.target.value) })} /></Field>)}</div>
            </> : <p>Select any object on the map, or add a unit, stairs, elevator, corridor or wall.</p>}
            <button type="button" onClick={() => {
              if (!confirmDiscard()) return;
              setDraft({ ...draft, units: draft.baselineUnits, features: draft.baselineFeatures,
                changed: [], removed: [], removedUnits: [], restoredIds: [], selection: draft.baselineUnits.some(unit => `unit:${unit.id}` === draft.selection) ||
                  draft.baselineFeatures.some(feature => `feature:${feature.id}` === draft.selection) ? draft.selection : '' });
              setNotice('All unsaved floor layout changes discarded.');
            }}>Cancel layout changes</button>
          </ActionForm>
        </fieldset>
      </>,
    } : undefined} />
    {addingFeature && draft && <StructuralFeatureDialog opener={addFeatureButton}
      onClose={() => setAddingFeature(false)} onAdd={options => { add(options); setAddingFeature(false); }} />}
    {restoringUnit && draft && <RestoreUnitDialog opener={restoreUnitButton} excludedIds={draft.units.map(unit => unit.id)}
      onClose={() => setRestoringUnit(false)} onRestore={unit => {
        const x = Math.ceil(Math.max(0, ...items.map(item => shape(item).x + shape(item).width + 10)) / layoutGridSize) * layoutGridSize;
        const restored = { ...unit, deletedAt: null, floorId: draft.floorId, x, y: 0 };
        const key = `unit:${unit.id}`;
        setDraft({ ...draft, units: [...draft.units, restored], restoredIds: [...draft.restoredIds, unit.id],
          selection: key, changed: [...draft.changed, key] });
        setViewport(current => ({ width: Math.max(current.width, x + restored.width + 20),
          height: Math.max(current.height, restored.height + 20) }));
        setNotice('Original unit restored in this draft with all history. Save layout to reactivate it.');
        setRestoringUnit(false);
      }} />}
  </>;
}
