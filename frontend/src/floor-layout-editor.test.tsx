import React from 'react';
import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { FloorLayoutEditor } from './floor-layout-editor';
import { Application } from './context';
import type { BuildingMap, Role } from './types';

beforeAll(() => {
  Object.defineProperty(HTMLDialogElement.prototype, 'showModal', {
    configurable: true, value: function(this: HTMLDialogElement) { this.setAttribute('open', ''); },
  });
  Object.defineProperty(HTMLDialogElement.prototype, 'close', {
    configurable: true, value: function(this: HTMLDialogElement) { this.removeAttribute('open'); },
  });
});
afterAll(() => {
  Reflect.deleteProperty(HTMLDialogElement.prototype, 'showModal');
  Reflect.deleteProperty(HTMLDialogElement.prototype, 'close');
});

const map: BuildingMap = {
  floors: [{ id: 'floor', number: 1, name: 'First floor', version: 'floor-version' },
    { id: 'second', number: 2, name: 'Second floor', version: 'floor-version' }],
  units: [{ id: 'unit', buildingId: 'building', floorId: 'floor', number: '101', area: 40,
    rooms: 2, type: 'Apartment', isCommonSpace: false, x: 10, y: 20, width: 90, height: 80, version: 'unit-version' },
    { id: 'other', buildingId: 'building', floorId: 'floor', number: '102', area: 40,
      isCommonSpace: false, x: 120, y: 20, width: 90, height: 80, version: 'other-version' }],
  features: [{ id: 'hall', buildingId: 'building', floorId: 'floor', kind: 'Corridor', label: 'Hall',
    x: 30, y: 100, width: 24, height: 12, quarterTurns: 0, version: 'hall-version' }],
  occupiedUnitIds: null, openWorkOrderUnitIds: [], unitStatuses: [],
};
function editor(role: Role = 'BuildingManager', grantBuilding = 'building', data = map) {
  const api = vi.fn().mockResolvedValue({ units: [], features: [] });
  const refresh = vi.fn();
  const context = { api, refresh, buildingId: 'building', buildings: [], revision: 0, unreadCount: 0, download: vi.fn(),
    profile: { id: 'account', personId: 'person',
      roles: [{ id: 'grant', role, buildingId: grantBuilding, version: 'grant-version' }] } };
  const view = render(<Application.Provider value={context}><FloorLayoutEditor map={data} /></Application.Provider>);
  const toggle = screen.queryByRole('button', { name: 'Edit floor layout' });
  if (toggle) fireEvent.click(toggle);
  return { ...view, api, refresh, context };
}
const choose = (key: string) => fireEvent.change(screen.getByLabelText('Layout object'), { target: { value: key } });
const change = (field: string, value: string) => fireEvent.change(screen.getByLabelText(`Layout ${field}`), { target: { value } });
const save = () => fireEvent.submit(screen.getByRole('form', { name: 'Floor layout' }));

test.each<Role>(['Resident', 'Technician'])('%s does not get edit controls', role => {
  editor(role);
  expect(screen.queryByRole('region', { name: 'Floor layout editor' })).not.toBeInTheDocument();
});
test('a different building manager cannot edit', () => {
  editor('BuildingManager', 'other');
  expect(screen.queryByRole('button', { name: 'Edit floor layout' })).not.toBeInTheDocument();
});
test.each<Role>(['Administrator', 'BuildingManager'])('%s retains multiple moves without a selection discard popup and saves once', async role => {
  const { api, refresh } = editor(role, role === 'Administrator' ? 'other' : 'building');
  const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false);
  choose('unit:unit'); change('x', '120');
  expect(await screen.findByRole('button', { name: 'Save layout' })).toBeDisabled();
  choose('unit:other'); change('x', '10');
  choose('feature:hall'); change('y', '120');
  choose('unit:unit');
  expect(screen.getByLabelText('Layout x')).toHaveValue(120);
  expect(confirm).not.toHaveBeenCalled();
  expect(api).not.toHaveBeenCalled();
  expect(screen.getByRole('button', { name: 'Save layout' })).toBeEnabled();
  api.mockResolvedValue({ units: [{ ...map.units[0], x: 120, version: 'saved' },
    { ...map.units[1], x: 10, version: 'saved-other' }],
    features: [{ ...map.features![0], y: 120, version: 'saved-hall' }] });
  save();
  await waitFor(() => expect(refresh).toHaveBeenCalledOnce());
  expect(api).toHaveBeenCalledOnce();
  expect(api).toHaveBeenCalledWith('/buildings/building/floors/floor/layout', 'PUT', {
    units: [{ id: 'unit', layout: { x: 120, y: 20, width: 90, height: 80, version: 'unit-version' } },
      { id: 'other', layout: { x: 10, y: 20, width: 90, height: 80, version: 'other-version' } }],
    features: [{ id: 'hall', layout: expect.objectContaining({ y: 120, version: 'hall-version' }) }],
    newUnits: [], newFeatures: [], removedFeatures: [], removedUnits: [], restoredUnits: [],
  });
  expect(await screen.findByRole('button', { name: 'Save layout' })).toBeDisabled();
  change('x', '121');
  save();
  await waitFor(() => expect(api).toHaveBeenCalledTimes(2));
  expect(api.mock.calls[1][2].units[0].layout.version).toBe('saved');
  confirm.mockRestore();
});
test('Cancel discards the entire floor, not just the selected object, and protects accidental loss', () => {
  const { api } = editor();
  choose('unit:unit'); change('x', '0');
  choose('feature:hall'); change('y', '180');
  const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false);
  fireEvent.click(screen.getByRole('button', { name: 'Cancel layout changes' }));
  expect(screen.getByLabelText('Layout y')).toHaveValue(180);
  confirm.mockReturnValue(true);
  fireEvent.click(screen.getByRole('button', { name: 'Cancel layout changes' }));
  expect(screen.getByLabelText('Layout y')).toHaveValue(100);
  choose('unit:unit');
  expect(screen.getByLabelText('Layout x')).toHaveValue(10);
  expect(screen.getByRole('button', { name: 'Save layout' })).toBeDisabled();
  expect(api).not.toHaveBeenCalled();
  confirm.mockRestore();
});
test('only floor changes and Finish editing prompt to discard the whole draft', () => {
  editor();
  choose('unit:unit'); change('x', '0');
  const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false);
  fireEvent.change(screen.getByLabelText('Floor'), { target: { value: 'second' } });
  expect(screen.getByLabelText('Floor')).toHaveValue('floor');
  fireEvent.click(screen.getByRole('button', { name: 'Finish editing layout' }));
  expect(screen.getByRole('region', { name: 'Floor layout editor' })).toBeInTheDocument();
  expect(confirm).toHaveBeenCalledTimes(2);
  confirm.mockReturnValue(true);
  fireEvent.change(screen.getByLabelText('Floor'), { target: { value: 'second' } });
  expect(screen.getByLabelText('Floor')).toHaveValue('second');
  expect(screen.getByRole('button', { name: 'Save layout' })).toBeDisabled();
  confirm.mockRestore();
});
test('every changed object participates in validation even when another one is selected; exact edge contact is allowed', async () => {
  const { api } = editor();
  choose('unit:unit'); change('x', '31');
  choose('feature:hall');
  expect(screen.getByRole('button', { name: 'Save layout' })).toBeDisabled();
  expect(screen.getByText(layoutMessage)).toBeVisible();
  save();
  await screen.findByRole('alert');
  expect(api).not.toHaveBeenCalled();
  choose('unit:unit'); change('x', '30');
  expect(screen.getByRole('button', { name: 'Save layout' })).toBeEnabled();
});
const layoutMessage = 'Layout overlaps another object on this floor. Move or resize it before saving. Edges may touch.';
test('unrelated old overlaps do not prevent repairing another object', () => {
  editor('BuildingManager', 'building', { ...map,
    units: [...map.units, { ...map.units[0], id: 'old-overlap', x: 10 }] });
  choose('feature:hall'); change('y', '140');
  expect(screen.getByRole('button', { name: 'Save layout' })).toBeEnabled();
});
test('a failed floor save keeps every draft and original version across a refresh and retries without partial writes', async () => {
  const { api, context, rerender, refresh } = editor();
  choose('unit:unit'); change('x', '0');
  choose('feature:hall'); change('y', '180');
  api.mockRejectedValueOnce(new Error('Concurrent floor edit. Reload before saving.'));
  save();
  expect(await screen.findByRole('alert')).toHaveTextContent('Concurrent floor edit.');
  rerender(<Application.Provider value={context}><FloorLayoutEditor map={{ ...map,
    units: [{ ...map.units[0], version: 'external' }, map.units[1]] }} /></Application.Provider>);
  choose('unit:unit');
  expect(screen.getByLabelText('Layout x')).toHaveValue(0);
  choose('feature:hall');
  expect(screen.getByLabelText('Layout y')).toHaveValue(180);
  save();
  await waitFor(() => expect(refresh).toHaveBeenCalledOnce());
  expect(api.mock.calls[1][2].units[0].layout.version).toBe('unit-version');
});
test('new units and features keep metadata across selection changes and save with existing moves', async () => {
  const { api, refresh } = editor();
  fireEvent.click(screen.getByRole('button', { name: 'Add unit' }));
  const unitKey = (screen.getByLabelText('Layout object') as HTMLSelectElement).value;
  fireEvent.change(screen.getByLabelText('Unit number or common-area label'), { target: { value: '103' } });
  fireEvent.change(screen.getByLabelText('Area (m²)'), { target: { value: '8.5' } });
  fireEvent.change(screen.getByLabelText('Unit type'), { target: { value: 'Storage' } });
  fireEvent.change(screen.getByLabelText('Room count'), { target: { value: '3' } });
  change('x', '300');
  fireEvent.click(screen.getByRole('button', { name: 'Add structural feature' }));
  fireEvent.change(screen.getByLabelText('Feature label'), { target: { value: 'East stairs' } });
  fireEvent.change(screen.getByLabelText('Feature kind'), { target: { value: 'Stairwell' } });
  fireEvent.click(screen.getByRole('button', { name: 'Add to floor' }));
  change('x', '200'); change('y', '200');
  choose(unitKey);
  expect(screen.getByLabelText('Unit type')).toHaveValue('Storage');
  expect(screen.getByLabelText('Room count')).toHaveValue(3);
  expect(screen.getByLabelText('Area (m²)')).toHaveValue(8.5);
  choose('unit:unit'); change('x', '0');
  save();
  await waitFor(() => expect(refresh).toHaveBeenCalledOnce());
  const body = api.mock.calls[0][2];
  expect(body.newUnits).toHaveLength(1);
  expect(body.newUnits[0].unit).toMatchObject({ number: '103', area: 8.5, type: 'Storage', rooms: 3, x: 300 });
  expect(body.newFeatures[0].feature).toMatchObject({ label: 'East stairs', kind: 'Stairwell', x: 200, y: 200 });
  expect(body.units).toHaveLength(1);
});
test('incomplete off-selection drafts also block Save until completed or removed', () => {
  editor();
  fireEvent.click(screen.getByRole('button', { name: 'Add unit' }));
  const newUnit = (screen.getByLabelText('Layout object') as HTMLSelectElement).value;
  choose('unit:unit'); change('x', '0');
  expect(screen.getByRole('button', { name: 'Save layout' })).toBeDisabled();
  expect(screen.getByText(/Complete the details and valid dimensions/)).toBeVisible();
  choose(newUnit);
  fireEvent.click(screen.getByRole('button', { name: 'Delete unit' }));
  expect(screen.getByRole('button', { name: 'Save layout' })).toBeEnabled();
  choose('unit:unit');
  expect(screen.getByLabelText('Layout x')).toHaveValue(0);
});
test('feature removal stays local until the whole floor is saved; Cancel restores it', async () => {
  const { api, refresh } = editor();
  choose('feature:hall');
  const confirm = vi.spyOn(window, 'confirm').mockReturnValue(true);
  fireEvent.click(screen.getByRole('button', { name: 'Remove layout feature' }));
  expect(screen.queryByRole('button', { name: 'Hall (Corridor)' })).not.toBeInTheDocument();
  expect(api).not.toHaveBeenCalled();
  fireEvent.click(screen.getByRole('button', { name: 'Cancel layout changes' }));
  choose('feature:hall');
  expect(screen.getByRole('button', { name: 'Hall (Corridor)' })).toBeInTheDocument();
  fireEvent.click(screen.getByRole('button', { name: 'Remove layout feature' }));
  save();
  await waitFor(() => expect(refresh).toHaveBeenCalledOnce());
  expect(api.mock.calls[0][2].removedFeatures).toEqual([{ id: 'hall', version: 'hall-version' }]);
  confirm.mockRestore();
});
test('pending save prevents competing writes, additions and scope changes', async () => {
  const { api } = editor();
  let resolve!: (value: unknown) => void;
  api.mockImplementation(() => new Promise(done => { resolve = done; }));
  choose('unit:unit'); change('x', '0');
  save();
  await waitFor(() => expect(screen.getByLabelText('Floor')).toBeDisabled());
  expect(screen.getByRole('button', { name: 'Add unit' })).toBeDisabled();
  expect(screen.getByRole('button', { name: 'Finish editing layout' })).toBeDisabled();
  save();
  expect(api).toHaveBeenCalledOnce();
  await act(async () => resolve({ units: [], features: [] }));
});
test('keyboard uses exact increments and keeps feature focus without a discard prompt', () => {
  editor();
  const hall = screen.getByRole('button', { name: 'Hall (Corridor)' });
  act(() => hall.focus());
  fireEvent.keyDown(hall, { key: 'ArrowRight', shiftKey: true });
  expect(screen.getByLabelText('Layout x')).toHaveValue(40);
  expect(hall).toHaveFocus();
  fireEvent.keyDown(hall, { key: 'ArrowRight' });
  expect(screen.getByLabelText('Layout x')).toHaveValue(41);
  change('x', '41.0625');
  expect(hall.querySelector('[data-feature-id] rect')).toHaveAttribute('x', '41.0625');
});
test('hover/focus details stay adjacent, Escape dismisses them and scrolling clears stale anchors', () => {
  editor();
  const hall = screen.getByRole('button', { name: 'Hall (Corridor)' });
  fireEvent.mouseEnter(hall, { clientX: 100, clientY: 120 });
  expect(screen.getByRole('tooltip')).toHaveTextContent('Position: 30, 100');
  expect(screen.getByRole('tooltip')).toHaveStyle({ left: '114px', top: '134px' });
  fireEvent.keyDown(hall, { key: 'Escape' });
  expect(screen.queryByRole('tooltip')).not.toBeInTheDocument();
  act(() => hall.focus());
  expect(screen.getByRole('tooltip')).toBeVisible();
  fireEvent.scroll(window);
  expect(screen.queryByRole('tooltip')).not.toBeInTheDocument();
});
test.each(['unit:unit', 'feature:hall'])('dragging %s keeps a fixed viewport through pointer release, snaps and cancels capture safely', key => {
  editor();
  const preview = screen.getByLabelText('Layout placement preview');
  const matrix = { inverse: () => ({ a: 1, b: 0, c: 0, d: 1 }) };
  Object.defineProperty(preview, 'getScreenCTM', { value: () => matrix });
  Object.defineProperty(preview, 'setPointerCapture', { value: vi.fn() });
  const target = preview.querySelector(`[data-layout-object="${key}"] rect`)!;
  const originalViewBox = preview.getAttribute('viewBox');
  function pointer(type: string, x: number, y: number, id = 1, altKey = false) {
    const event = new MouseEvent(type, { bubbles: true, button: 0, clientX: x, clientY: y, altKey });
    Object.defineProperty(event, 'pointerId', { value: id });
    fireEvent(type === 'pointerdown' ? target : preview, event);
  }
  pointer('pointerdown', 100, 100);
  pointer('pointermove', 101, 100);
  expect(screen.getByRole('button', { name: 'Save layout' })).toBeDisabled();
  pointer('pointermove', 135, 125);
  expect(screen.getByLabelText('Layout x')).toHaveValue(key === 'unit:unit' ? 50 : 70);
  pointer('pointermove', 200, 200, 2);
  expect(screen.getByLabelText('Layout x')).toHaveValue(key === 'unit:unit' ? 50 : 70);
  pointer('pointerup', 135, 125);
  expect(preview).toHaveAttribute('viewBox', originalViewBox);
  pointer('pointerdown', 100, 100);
  const before = (screen.getByLabelText('Layout x') as HTMLInputElement).value;
  pointer('pointermove', 123, 123, 1, true);
  expect(screen.getByLabelText('Layout x')).toHaveValue(Number(before) + 23);
  pointer('pointercancel', 123, 123);
  expect(screen.getByLabelText('Layout x')).toHaveValue(Number(before));
  expect(preview).toHaveAttribute('viewBox', originalViewBox);
});
test('only explicit Fit floor changes the viewport after numeric moves', () => {
  editor();
  const preview = screen.getByLabelText('Layout placement preview');
  const before = preview.getAttribute('viewBox');
  choose('unit:unit'); change('x', '1000');
  expect(preview).toHaveAttribute('viewBox', before);
  fireEvent.click(screen.getByRole('button', { name: 'Fit floor' }));
  expect(preview).toHaveAttribute('viewBox', '0 0 1100 122');
});

test('toolbar groups all layout controls and enables deletion only for the selected kind', () => {
  editor();
  const toolbar = within(screen.getByRole('group', { name: 'Layout toolbar' }));
  for (const name of ['Add unit', 'Add structural feature', 'Delete unit', 'More canvas space', 'Fit floor'])
    expect(toolbar.getByRole('button', { name })).toBeVisible();
  expect(toolbar.getByRole('checkbox', { name: 'Snap to grid and edges' })).toBeChecked();
  expect(toolbar.getByRole('combobox', { name: 'Layout object' })).toBeVisible();
  expect(toolbar.getByRole('button', { name: 'Delete unit' })).toBeDisabled();
  choose('unit:unit');
  expect(toolbar.getByRole('button', { name: 'Delete unit' })).toBeEnabled();
  choose('feature:hall');
  expect(toolbar.getByRole('button', { name: 'Delete unit' })).toBeDisabled();
  expect(toolbar.getByRole('button', { name: 'Remove layout feature' })).toBeEnabled();
});

test('saved-unit deletion is staged, cancellable, retained on failure and saved atomically with other moves', async () => {
  const { api, refresh, context, rerender } = editor();
  const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false);
  choose('unit:unit');
  fireEvent.click(screen.getByRole('button', { name: 'Delete unit' }));
  expect(screen.getByRole('button', { name: '101 (unit)' })).toBeVisible();
  confirm.mockReturnValue(true);
  fireEvent.click(screen.getByRole('button', { name: 'Delete unit' }));
  expect(screen.queryByRole('button', { name: '101 (unit)' })).not.toBeInTheDocument();
  expect(api).not.toHaveBeenCalled();
  fireEvent.click(screen.getByRole('button', { name: 'Cancel layout changes' }));
  expect(screen.getByRole('button', { name: '101 (unit)' })).toBeVisible();
  choose('unit:unit');
  fireEvent.click(screen.getByRole('button', { name: 'Delete unit' }));
  choose('unit:other'); change('x', '10');
  api.mockRejectedValueOnce(new Error('Only unused units can be deleted.'));
  save();
  expect(await screen.findByRole('alert')).toHaveTextContent('Only unused units');
  rerender(<Application.Provider value={context}><FloorLayoutEditor map={{ ...map }} /></Application.Provider>);
  expect(screen.queryByRole('button', { name: '101 (unit)' })).not.toBeInTheDocument();
  expect(screen.getByLabelText('Layout x')).toHaveValue(10);
  save();
  await waitFor(() => expect(refresh).toHaveBeenCalledOnce());
  expect(api.mock.calls[1][2]).toMatchObject({
    removedUnits: [{ id: 'unit', version: 'unit-version' }],
    units: [{ id: 'other', layout: expect.objectContaining({ x: 10 }) }],
  });
  expect(screen.queryByRole('option', { name: /^101/ })).not.toBeInTheDocument();
  confirm.mockRestore();
});

test.each(['Stairwell', 'Elevator', 'Corridor', 'Wall'])('structural options configure %s before adding a draggable draft', async kind => {
  const { api } = editor();
  fireEvent.click(screen.getByRole('button', { name: 'Add structural feature' }));
  const dialog = within(screen.getByRole('dialog', { name: 'Add structural feature' }));
  expect(dialog.getByLabelText('Feature kind')).toHaveFocus();
  expect(dialog.getByLabelText('Feature kind').querySelectorAll('option')).toHaveLength(4);
  fireEvent.change(dialog.getByLabelText('Feature kind'), { target: { value: kind } });
  fireEvent.change(dialog.getByLabelText('Feature label'), { target: { value: 'East feature' } });
  fireEvent.change(dialog.getByLabelText('Feature rotation'), { target: { value: '1' } });
  const fixed = kind === 'Stairwell' || kind === 'Elevator';
  if (!fixed) {
    fireEvent.change(dialog.getByLabelText('Feature width (layout units)'), { target: { value: '80' } });
    fireEvent.change(dialog.getByLabelText('Feature height (layout units)'), { target: { value: '150' } });
  }
  expect(screen.getByLabelText('Layout object').querySelectorAll('option')).toHaveLength(4);
  fireEvent.click(dialog.getByRole('button', { name: 'Add to floor' }));
  expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  if (fixed) expect(screen.queryByLabelText('Layout width')).not.toBeInTheDocument();
  else {
    expect(screen.getByLabelText('Layout width')).toHaveValue(80);
    expect(screen.getByLabelText('Layout height')).toHaveValue(150);
  }
  expect(screen.getByLabelText('Feature kind')).toHaveValue(kind);
  expect(screen.getByLabelText('Layout placement preview')).toHaveAttribute('viewBox', fixed ? '0 0 400 122' : '0 0 400 170');
  expect(api).not.toHaveBeenCalled();
  change('x', '300'); change('y', '200');
  save();
  await waitFor(() => expect(api).toHaveBeenCalledOnce());
  expect(api.mock.calls[0][2].newFeatures).toEqual([{ id: expect.any(String),
    feature: expect.objectContaining({ kind, label: 'East feature', quarterTurns: 1,
      width: fixed ? 90 : 80, height: fixed ? 80 : 150, x: 300, y: 200 }) }]);
});

test.each(['Stairwell', 'Elevator'])('new %s has fixed dimensions and remains movable after adding', async kind => {
  const { api } = editor();
  fireEvent.click(screen.getByRole('button', { name: 'Add structural feature' }));
  const dialog = within(screen.getByRole('dialog'));
  fireEvent.change(dialog.getByLabelText('Feature kind'), { target: { value: kind } });
  expect(dialog.queryByLabelText('Feature width (layout units)')).not.toBeInTheDocument();
  expect(dialog.getByText(/Fixed size: 90/)).toBeVisible();
  fireEvent.click(dialog.getByRole('button', { name: 'Add to floor' }));
  expect(screen.queryByLabelText('Layout width')).not.toBeInTheDocument();
  expect(screen.queryByLabelText('Layout height')).not.toBeInTheDocument();
  change('x', '300'); change('y', '200');
  expect(api).not.toHaveBeenCalled();
  save();
  await waitFor(() => expect(api).toHaveBeenCalledOnce());
  expect(api.mock.calls[0][2].newFeatures[0].feature).toMatchObject({ width: 90, height: 80, x: 300, y: 200 });
});

test('switching structural kinds enforces fixed sizes while preserving custom labels', () => {
  editor();
  const open = screen.getByRole('button', { name: 'Add structural feature' });
  fireEvent.click(open);
  let dialog = within(screen.getByRole('dialog'));
  fireEvent.change(dialog.getByLabelText('Feature width (layout units)'), { target: { value: '125.5' } });
  fireEvent.change(dialog.getByLabelText('Feature label'), { target: { value: 'East core' } });
  fireEvent.change(dialog.getByLabelText('Feature kind'), { target: { value: 'Stairwell' } });
  expect(dialog.queryByLabelText('Feature width (layout units)')).not.toBeInTheDocument();
  fireEvent.change(dialog.getByLabelText('Feature kind'), { target: { value: 'Elevator' } });
  fireEvent.change(dialog.getByLabelText('Feature kind'), { target: { value: 'Corridor' } });
  expect(dialog.getByLabelText('Feature width (layout units)')).toHaveValue(60);
  expect(dialog.getByLabelText('Feature height (layout units)')).toHaveValue(40);
  expect(dialog.getByLabelText('Feature label')).toHaveValue('East core');
  fireEvent.click(dialog.getByRole('button', { name: 'Cancel' }));
  fireEvent.click(open);
  dialog = within(screen.getByRole('dialog'));
  fireEvent.change(dialog.getByLabelText('Feature kind'), { target: { value: 'Elevator' } });
  expect(dialog.queryByLabelText('Feature width (layout units)')).not.toBeInTheDocument();
  fireEvent.change(dialog.getByLabelText('Feature kind'), { target: { value: 'Wall' } });
  expect(dialog.getByLabelText('Feature width (layout units)')).toHaveValue(60);
  expect(dialog.getByLabelText('Feature height (layout units)')).toHaveValue(40);
  fireEvent.click(dialog.getByRole('button', { name: 'Cancel' }));
  choose('feature:hall');
  fireEvent.change(screen.getByLabelText('Feature kind'), { target: { value: 'Elevator' } });
  expect(screen.queryByLabelText('Layout width')).not.toBeInTheDocument();
  expect(screen.queryByLabelText('Layout height')).not.toBeInTheDocument();
});

test('cancelling structural options preserves other edits; invalid options never enter the canvas', () => {
  const { api } = editor();
  choose('unit:unit'); change('x', '0');
  const open = screen.getByRole('button', { name: 'Add structural feature' });
  fireEvent.click(open);
  let dialog = within(screen.getByRole('dialog'));
  fireEvent.change(dialog.getByLabelText('Feature label'), { target: { value: '   ' } });
  fireEvent.click(dialog.getByRole('button', { name: 'Add to floor' }));
  expect(dialog.getByRole('alert')).toHaveTextContent('Enter a feature label');
  fireEvent.click(dialog.getByRole('button', { name: 'Cancel' }));
  expect(open).toHaveFocus();
  expect(screen.getByLabelText('Layout x')).toHaveValue(0);
  fireEvent.click(open);
  dialog = within(screen.getByRole('dialog'));
  fireEvent.change(dialog.getByLabelText('Feature width (layout units)'), { target: { value: '0' } });
  fireEvent.click(dialog.getByRole('button', { name: 'Add to floor' }));
  expect(screen.getByRole('dialog')).toBeVisible();
  fireEvent(screen.getByRole('dialog'), new Event('cancel', { bubbles: true, cancelable: true }));
  expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  expect(screen.getByLabelText('Layout object').querySelectorAll('option')).toHaveLength(4);
  expect(api).not.toHaveBeenCalled();
});

test('restoring explicitly selects the original record and sends its identity only on Save', async () => {
  const { api } = editor();
  const archived = { ...map.units[0], id: 'archived-original', version: 'archive-version', deletedAt: '2026-12-01T10:00:00Z' };
  api.mockResolvedValueOnce({ items: [archived, map.units[0]], total: 2 });
  fireEvent.click(screen.getByRole('button', { name: 'Restore removed unit' }));
  const dialog = within(screen.getByRole('dialog', { name: 'Restore removed unit' }));
  expect(dialog.getByRole('button', { name: 'Restore to floor' })).toBeDisabled();
  const picker = await dialog.findByLabelText('Removed unit');
  expect(picker.querySelectorAll('option')).toHaveLength(2);
  expect(dialog.getByText(/does not reactivate old leases/)).toBeVisible();
  fireEvent.change(picker, { target: { value: archived.id } });
  fireEvent.click(dialog.getByRole('button', { name: 'Restore to floor' }));
  expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  expect(api).toHaveBeenCalledOnce();
  change('x', '500');
  save();
  await waitFor(() => expect(api).toHaveBeenCalledTimes(2));
  expect(api.mock.calls[1][2]).toMatchObject({
    newUnits: [], units: [], restoredUnits: [{ id: archived.id, layout: {
      x: 500, y: 0, width: 90, height: 80, version: 'archive-version',
    } }],
  });
});

test('cancelling a staged restoration never deletes the original archived record', async () => {
  const { api } = editor();
  const confirm = vi.spyOn(window, 'confirm').mockReturnValue(true);
  api.mockResolvedValueOnce({ items: [{ ...map.units[0], id: 'removed', deletedAt: '2026-12-01T10:00:00Z' }], total: 1 });
  fireEvent.click(screen.getByRole('button', { name: 'Restore removed unit' }));
  fireEvent.change(await screen.findByLabelText('Removed unit'), { target: { value: 'removed' } });
  fireEvent.click(screen.getByRole('button', { name: 'Restore to floor' }));
  fireEvent.click(screen.getByRole('button', { name: 'Delete unit' }));
  expect(confirm).not.toHaveBeenCalled();
  expect(screen.getByRole('button', { name: 'Save layout' })).toBeDisabled();
  expect(screen.queryByRole('option', { name: /removed/ })).not.toBeInTheDocument();
  expect(api).toHaveBeenCalledOnce();
  confirm.mockRestore();
});

test('removed-unit lookup distinguishes failure, retry and an empty result', async () => {
  const { api } = editor();
  api.mockRejectedValueOnce(new Error('Lookup unavailable'));
  fireEvent.click(screen.getByRole('button', { name: 'Restore removed unit' }));
  expect(await screen.findByText('Lookup unavailable')).toBeVisible();
  expect(screen.queryByText('No removed units are available to restore.')).not.toBeInTheDocument();
  api.mockResolvedValueOnce({ items: [], total: 0 });
  fireEvent.click(screen.getByRole('button', { name: 'Retry removed units' }));
  expect(await screen.findByText('No removed units are available to restore.')).toBeVisible();
  expect(screen.getByRole('button', { name: 'Restore to floor' })).toBeDisabled();
});
