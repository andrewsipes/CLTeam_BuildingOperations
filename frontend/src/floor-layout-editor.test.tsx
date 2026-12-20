import React from 'react';
import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { FloorLayoutEditor } from './floor-layout-editor';
import { FloorMap } from './floor-map';
import { Application } from './context';
import type { BuildingMap, Role } from './types';

const map: BuildingMap = {
  floors: [{ id: 'floor', number: 1, name: 'First floor', version: 'floor-version' }],
  units: [{ id: 'unit', buildingId: 'building', floorId: 'floor', number: '101', area: 40, rooms: 2,
    isCommonSpace: false, x: 10, y: 20, width: 90, height: 80, version: 'unit-version' }],
  features: [{ id: 'hall', buildingId: 'building', floorId: 'floor', kind: 'Corridor', label: 'Hall',
    x: 30, y: 100, width: 24, height: 12, quarterTurns: 0, version: 'hall-version' }],
  occupiedUnitIds: null, openWorkOrderUnitIds: [], unitStatuses: [],
};
beforeAll(() => {
  Object.defineProperty(HTMLDialogElement.prototype, 'showModal', {
    configurable: true, value: function (this: HTMLDialogElement) { this.setAttribute('open', ''); },
  });
  Object.defineProperty(HTMLDialogElement.prototype, 'close', {
    configurable: true, value: function (this: HTMLDialogElement) { this.removeAttribute('open'); },
  });
});
afterAll(() => {
  Reflect.deleteProperty(HTMLDialogElement.prototype, 'showModal');
  Reflect.deleteProperty(HTMLDialogElement.prototype, 'close');
});
function editor(role: Role = 'BuildingManager', grantBuilding = 'building', data = map, startEditing = true) {
  const api = vi.fn().mockResolvedValue({ ...map.units[0], version: 'next-version' });
  const refresh = vi.fn();
  const context = { api, refresh, buildingId: 'building', buildings: [], revision: 0, unreadCount: 0, download: vi.fn(),
    profile: { id: 'account', personId: 'person', displayName: 'Synthetic account',
      roles: [{ id: 'grant', role, buildingId: grantBuilding, version: 'grant-version' }] } };
  const view = render(<Application.Provider value={context}><FloorLayoutEditor map={data} /></Application.Provider>);
  const toggle = screen.queryByRole('button', { name: 'Edit floor layout' });
  if (startEditing && toggle) fireEvent.click(toggle);
  return { ...view, api, refresh, context };
}
test.each<Role>(['Resident', 'Technician'])('does not render a layout editor for %s alone', role => {
  editor(role);
  expect(screen.queryByRole('region', { name: 'Floor layout editor' })).not.toBeInTheDocument();
  expect(screen.queryByRole('button', { name: 'Edit floor layout' })).not.toBeInTheDocument();
});
test('a manager of a different building cannot edit the selected building', () => {
  editor('BuildingManager', 'other');
  expect(screen.queryByRole('region', { name: 'Floor layout editor' })).not.toBeInTheDocument();
});

test.each<Role>(['Administrator', 'BuildingManager'])('%s can save unit and structural feature placement', async role => {
  const { api, refresh } = editor(role, role === 'Administrator' ? 'other' : 'building');
  fireEvent.change(screen.getByLabelText('Layout object'), { target: { value: 'unit:unit' } });
  fireEvent.change(screen.getByLabelText('Layout x'), { target: { value: '65' } });
  fireEvent.submit(screen.getByRole('form', { name: 'Position 101' }));
  await waitFor(() => expect(refresh).toHaveBeenCalledOnce());
  expect(api).toHaveBeenCalledWith('/buildings/building/units/unit/layout', 'PUT',
    { x: 65, y: 20, width: 90, height: 80, version: 'unit-version' });
  api.mockResolvedValue({ ...map.features![0], version: 'next-feature-version' });
  fireEvent.change(screen.getByLabelText('Layout object'), { target: { value: 'feature:hall' } });
  fireEvent.change(screen.getByLabelText('Layout x'), { target: { value: '75' } });
  fireEvent.submit(screen.getByRole('form', { name: 'Edit Hall' }));
  await waitFor(() => expect(refresh).toHaveBeenCalledTimes(2));
  expect(api).toHaveBeenCalledWith('/buildings/building/layout-features/hall', 'PUT',
    expect.objectContaining({ x: 75, version: 'hall-version' }));
});

test('editing is part of the standard map and preserves the chosen floor, status colors and scale', () => {
  const data = { ...map, floors: [...map.floors, { ...map.floors[0], id: 'second', name: 'Second floor', number: 2 }],
    units: [{ ...map.units[0], floorId: 'second' }],
    unitStatuses: [{ unitId: 'unit', operationalState: 'Unavailable' as const, occupancy: null }] };
  const { container, api } = editor('BuildingManager', 'building', data, false);
  fireEvent.change(screen.getByLabelText('Floor'), { target: { value: 'second' } });
  const original = container.querySelector('svg.floor-map')!;
  const viewBox = original.getAttribute('viewBox');
  const fill = original.querySelector('rect')!.getAttribute('fill');
  fireEvent.click(screen.getByRole('button', { name: 'Edit floor layout' }));
  const preview = screen.getByLabelText('Layout placement preview');
  expect(container.querySelectorAll('svg.floor-map')).toHaveLength(1);
  expect(preview).toHaveAttribute('viewBox', viewBox);
  expect(preview.querySelector('[data-layout-object="unit:unit"] rect')).toHaveAttribute('fill', fill);
  expect(screen.getByLabelText('Floor')).toHaveValue('second');
  expect(screen.getByLabelText('Status')).toBeDisabled();
  fireEvent.click(screen.getByRole('button', { name: '101 (unit)' }));
  expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  fireEvent.change(screen.getByLabelText('Layout x'), { target: { value: '65' } });
  expect(preview.querySelector('[data-layout-object="unit:unit"] rect')).toHaveAttribute('x', '65');
  expect(api).not.toHaveBeenCalled();
});

test('finishing edit mode protects unsaved changes and restores normal popup behavior', () => {
  const { api } = editor();
  fireEvent.click(screen.getByRole('button', { name: '101 (unit)' }));
  fireEvent.change(screen.getByLabelText('Layout x'), { target: { value: '65' } });
  const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false);
  fireEvent.click(screen.getByRole('button', { name: 'Finish editing layout' }));
  expect(screen.getByLabelText('Layout x')).toHaveValue(65);
  confirm.mockReturnValue(true);
  fireEvent.click(screen.getByRole('button', { name: 'Finish editing layout' }));
  expect(screen.queryByRole('region', { name: 'Floor layout editor' })).not.toBeInTheDocument();
  fireEvent.click(screen.getByRole('link', { name: /101:/ }));
  expect(screen.getByRole('dialog')).toBeInTheDocument();
  expect(api).not.toHaveBeenCalled();
  confirm.mockRestore();
});

test('editing from all floors keeps the edited floor visible afterward and restores the status filter', () => {
  const data = { ...map, floors: [...map.floors, { ...map.floors[0], id: 'second', name: 'Second floor', number: 2 }] };
  const { container } = editor('BuildingManager', 'building', data, false);
  fireEvent.change(screen.getByLabelText('Status'), { target: { value: 'Unavailable' } });
  expect(container.querySelectorAll('svg.floor-map')).toHaveLength(2);
  fireEvent.click(screen.getByRole('button', { name: 'Edit floor layout' }));
  expect(screen.getByRole('button', { name: '101 (unit)' })).toBeInTheDocument();
  fireEvent.click(screen.getByRole('button', { name: 'Finish editing layout' }));
  expect(screen.getByLabelText('Floor')).toHaveValue('floor');
  expect(screen.getByLabelText('Status')).toHaveValue('Unavailable');
  expect(container.querySelectorAll('svg.floor-map')).toHaveLength(1);
  expect(screen.queryByRole('link', { name: /101:/ })).not.toBeInTheDocument();
});
test('keyboard and numeric placement save only versioned geometry and cancel restores saved values', async () => {
  const { api, refresh } = editor();
  fireEvent.change(screen.getByLabelText('Layout object'), { target: { value: 'unit:unit' } });
  fireEvent.keyDown(screen.getByLabelText('Layout placement preview'), { key: 'ArrowRight', shiftKey: true });
  expect(screen.getByLabelText('Layout x')).toHaveValue(20);
  fireEvent.change(screen.getByLabelText('Layout width'), { target: { value: '123.0625' } });
  fireEvent.click(screen.getByRole('button', { name: 'Cancel layout changes' }));
  expect(screen.getByLabelText('Layout x')).toHaveValue(10);
  expect(screen.getByLabelText('Layout width')).toHaveValue(90);
  fireEvent.keyDown(screen.getByLabelText('Layout placement preview'), { key: 'ArrowLeft', shiftKey: true });
  fireEvent.keyDown(screen.getByLabelText('Layout placement preview'), { key: 'ArrowLeft', shiftKey: true });
  expect(screen.getByLabelText('Layout x')).toHaveValue(0);
  fireEvent.submit(screen.getByRole('form', { name: 'Position 101' }));
  await waitFor(() => expect(refresh).toHaveBeenCalledOnce());
  expect(api).toHaveBeenCalledWith('/buildings/building/units/unit/layout', 'PUT',
    { x: 0, y: 20, width: 90, height: 80, version: 'unit-version' });
});
test('failed save preserves the draft and original version even if refreshed data arrives', async () => {
  const { api, context, rerender, refresh } = editor();
  api.mockRejectedValue(new Error('Layout changed in another session. Reload before saving.'));
  fireEvent.change(screen.getByLabelText('Layout object'), { target: { value: 'unit:unit' } });
  fireEvent.change(screen.getByLabelText('Layout x'), { target: { value: '77' } });
  rerender(<Application.Provider value={context}><FloorLayoutEditor map={{
    ...map, units: [{ ...map.units[0], version: 'concurrently-updated-version' }],
  }} /></Application.Provider>);
  fireEvent.submit(screen.getByRole('form', { name: 'Position 101' }));
  expect(await screen.findByRole('alert')).toHaveTextContent('Layout changed in another session');
  expect(screen.getByLabelText('Layout x')).toHaveValue(77);
  expect(api.mock.calls[0][2].version).toBe('unit-version');
  expect(refresh).not.toHaveBeenCalled();
});
test('creates a labelled rotated structural feature and protects dirty selection changes', async () => {
  const { api, refresh } = editor();
  api.mockResolvedValue({ ...map.features![0], id: 'created', version: 'created-version' });
  fireEvent.change(screen.getByLabelText('Feature kind'), { target: { value: 'Stairwell' } });
  fireEvent.change(screen.getByLabelText('Feature label'), { target: { value: 'West stairs' } });
  fireEvent.change(screen.getByLabelText('Feature rotation'), { target: { value: '1' } });
  const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false);
  fireEvent.change(screen.getByLabelText('Layout object'), { target: { value: 'unit:unit' } });
  expect(screen.getByLabelText('Feature label')).toHaveValue('West stairs');
  expect(confirm).toHaveBeenCalledOnce();
  fireEvent.submit(screen.getByRole('form', { name: 'Add structural feature' }));
  await waitFor(() => expect(refresh).toHaveBeenCalledOnce());
  expect(api).toHaveBeenCalledWith('/buildings/building/layout-features', 'POST',
    { floorId: 'floor', kind: 'Stairwell', label: 'West stairs', quarterTurns: 1, x: 0, y: 0, width: 60, height: 40 });
  confirm.mockRestore();
});
test('structural features remain visible under status filters and contribute to map bounds', () => {
  const { container } = render(<FloorMap map={{ ...map, features: [{ ...map.features![0], kind: 'Corridor', label: 'Hall', x: 900, width: 80 }] }} />);
  const feature = screen.getByRole('img', { name: 'Hall (Corridor)' });
  const bounds = screen.getByRole('group').getAttribute('viewBox')!;
  expect(Number(bounds.split(' ')[2])).toBeGreaterThanOrEqual(980);
  fireEvent.change(screen.getByLabelText('Status'), { target: { value: 'Unavailable' } });
  expect(feature).toBeInTheDocument();
  expect(container.querySelectorAll('[data-unit-id]')).toHaveLength(0);
  expect(within(screen.getByRole('complementary', { name: 'Map legend' })).queryByText('Occupied')).not.toBeInTheDocument();
});
test('editor offers only supported structural features and retains pointer selection', () => {
  editor();
  fireEvent.change(screen.getByLabelText('Layout object'), { target: { value: '' } });
  expect(within(screen.getByLabelText('Feature kind')).getAllByRole('option')
    .map(option => option.textContent)).toEqual(['Stairwell', 'Elevator', 'Corridor', 'Wall']);
  fireEvent.click(screen.getByRole('img', { name: 'Hall (Corridor)' }));
  expect(screen.getByLabelText('Layout object')).toHaveValue('feature:hall');
  expect(screen.getByLabelText('Layout x')).toHaveValue(30);
});

test.each(['unit', 'Stairwell', 'Elevator', 'Corridor', 'Wall'] as const)('first pointer gesture selects and moves %s without remounting or saving', kind => {
  const data = kind === 'unit' ? map : { ...map, features: [{ ...map.features![0], kind }] };
  const { api } = editor('BuildingManager', 'building', data);
  const preview = screen.getByLabelText('Layout placement preview');
  Object.defineProperty(preview, 'getScreenCTM', { value: () => ({ inverse: () => ({}) }) });
  Object.defineProperty(preview, 'setPointerCapture', { value: vi.fn() });
  vi.stubGlobal('DOMPoint', class {
    constructor(public x: number, public y: number) {}
    matrixTransform() { return this; }
  });
  try {
    const target = screen.getByRole('button', { name: kind === 'unit' ? '101 (unit)' : `Hall (${kind})` }).querySelector('rect')!;
    function pointer(type: string, x: number, y: number) {
      const event = new MouseEvent(type, { bubbles: true, button: 0, clientX: x, clientY: y });
      Object.defineProperty(event, 'pointerId', { value: 1 });
      fireEvent(type === 'pointerdown' ? target : preview, event);
    }
    pointer('pointerdown', 100, 100);
    expect(screen.getByLabelText('Layout object')).toHaveValue(kind === 'unit' ? 'unit:unit' : 'feature:hall');
    expect(screen.getByLabelText('Layout placement preview')).toBe(preview);
    pointer('pointermove', 140, 125);
    pointer('pointerup', 140, 125);
    expect(screen.getByLabelText('Layout x')).toHaveValue((kind === 'unit' ? 10 : 30) + 40);
    expect(screen.getByLabelText('Layout y')).toHaveValue((kind === 'unit' ? 20 : 100) + 25);
    expect(api).not.toHaveBeenCalled();
  } finally { vi.unstubAllGlobals(); }
});

test('preview tooltips follow hover and keyboard focus, dismiss with Escape, and keyboard selects before moving', async () => {
  editor();
  const hall = screen.getByRole('button', { name: 'Hall (Corridor)' });
  fireEvent.mouseEnter(hall, { clientX: 100, clientY: 120 });
  expect(screen.getByRole('tooltip')).toHaveTextContent('Hall (Corridor). Position: 30, 100. Size: 24 × 12.');
  expect(screen.getByRole('tooltip')).toHaveStyle({ left: '114px', top: '134px' });
  expect(hall).toHaveAttribute('aria-describedby', screen.getByRole('tooltip').id);
  fireEvent.keyDown(hall, { key: 'Escape' });
  expect(screen.queryByRole('tooltip')).not.toBeInTheDocument();
  fireEvent.mouseMove(hall, { clientX: 110, clientY: 130 });
  expect(screen.queryByRole('tooltip')).not.toBeInTheDocument();
  act(() => hall.focus());
  expect(screen.getByRole('tooltip')).toBeVisible();
  fireEvent.keyDown(hall, { key: 'ArrowRight', shiftKey: true });
  expect(screen.getByLabelText('Layout object')).toHaveValue('feature:hall');
  expect(screen.getByLabelText('Layout x')).toHaveValue(40);
  const selectedHall = screen.getByRole('button', { name: 'Hall (Corridor)' });
  expect(selectedHall).toHaveFocus();
  fireEvent.keyDown(selectedHall, { key: 'ArrowRight' });
  expect(screen.getByLabelText('Layout x')).toHaveValue(41);
  fireEvent.blur(selectedHall);
  fireEvent.mouseEnter(selectedHall, { clientX: 100, clientY: 120 });
  fireEvent.mouseLeave(selectedHall);
  fireEvent.mouseEnter(screen.getByRole('tooltip'));
  expect(screen.getByRole('tooltip')).toBeVisible();
  fireEvent.mouseLeave(screen.getByRole('tooltip'));
  await waitFor(() => expect(screen.queryByRole('tooltip')).not.toBeInTheDocument());
});

test('a delayed scroll does not erase the tooltip while the pointer still hits the same object', () => {
  editor();
  const hall = screen.getByRole('button', { name: 'Hall (Corridor)' });
  const descriptor = Object.getOwnPropertyDescriptor(document, 'elementFromPoint');
  const hit = vi.fn<() => Element | null>().mockReturnValue(hall);
  Object.defineProperty(document, 'elementFromPoint', { configurable: true, value: hit });
  try {
    fireEvent.mouseEnter(hall, { clientX: 100, clientY: 120 });
    fireEvent.scroll(window);
    expect(screen.getByRole('tooltip')).toBeVisible();
    hit.mockReturnValue(null);
    fireEvent.scroll(window);
    expect(screen.queryByRole('tooltip')).not.toBeInTheDocument();
  } finally {
    if (descriptor) Object.defineProperty(document, 'elementFromPoint', descriptor);
    else Reflect.deleteProperty(document, 'elementFromPoint');
  }
});

test('pointer movement shows details when an object appears beneath an already-positioned pointer', () => {
  editor();
  const hall = screen.getByRole('button', { name: 'Hall (Corridor)' });
  fireEvent.mouseMove(hall, { clientX: 100, clientY: 120 });
  expect(screen.getByRole('tooltip')).toHaveTextContent('Hall (Corridor)');
  fireEvent.keyDown(hall, { key: 'Escape' });
  fireEvent.mouseMove(hall, { clientX: 110, clientY: 130 });
  expect(screen.queryByRole('tooltip')).not.toBeInTheDocument();
});

test('direct object selection retains unsaved geometry when discard is rejected', () => {
  editor();
  fireEvent.click(screen.getByRole('button', { name: '101 (unit)' }));
  fireEvent.change(screen.getByLabelText('Layout x'), { target: { value: '77' } });
  const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false);
  fireEvent.click(screen.getByRole('button', { name: 'Hall (Corridor)' }));
  expect(confirm).toHaveBeenCalledOnce();
  expect(screen.getByLabelText('Layout object')).toHaveValue('unit:unit');
  expect(screen.getByLabelText('Layout x')).toHaveValue(77);
  confirm.mockRestore();
});
