import React from 'react';
import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { FloorMap, unitHref } from './floor-map';
import { UnitDetail } from './unit-detail';
import { Application } from './context';
import type { BuildingMap } from './types';

const map: BuildingMap = {
  floors: [
    { id: 'first', name: 'First floor', number: 1, version: 'v1' },
    { id: 'second', name: 'Second floor', number: 2, version: 'v2' },
  ],
  units: [
    { id: 'a', buildingId: 'building', floorId: 'first', number: 'A', area: 12, x: 0, y: 0, width: 90, height: 80, isCommonSpace: false, version: 'v1', rooms: 0 },
    { id: 'b', buildingId: 'building', floorId: 'first', number: 'B', area: 8, x: 500, y: 0, width: 90, height: 80, isCommonSpace: true, version: 'v2' },
    { id: 'c', buildingId: 'building', floorId: 'second', number: 'A', area: 14, x: 0, y: 0, width: 90, height: 80, isCommonSpace: false, version: 'v3' },
  ],
  occupiedUnitIds: ['a'], openWorkOrderUnitIds: ['b'],
  unitStatuses: [
    { unitId: 'a', occupancy: 'Occupied', operationalState: 'Normal' },
    { unitId: 'b', occupancy: null, operationalState: 'OpenIssue' },
  ],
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

test('unit popup keeps filters and URL, traps focus and restores its opener after closing', () => {
  const view = render(<FloorMap map={map} buildingName="Example building" />);
  fireEvent.change(screen.getByRole('combobox', { name: 'Floor' }), { target: { value: 'first' } });
  fireEvent.change(screen.getByRole('combobox', { name: 'Status' }), { target: { value: 'Normal' } });
  const link = screen.getByRole('link');
  act(() => link.focus());
  const location = window.location.href;
  fireEvent.click(link);
  const dialog = screen.getByRole('dialog', { name: 'Unit A' });
  expect(within(dialog).getByText('Example building')).toBeVisible();
  expect(within(dialog).getByText('Rooms').nextElementSibling).toHaveTextContent('0');
  expect(within(dialog).getByRole('heading')).toHaveFocus();
  expect(document.body.style.overflow).toBe('hidden');
  expect(link).not.toHaveAttribute('aria-describedby');
  fireEvent.keyDown(dialog, { key: 'Tab' });
  expect(within(dialog).getByRole('button', { name: 'Close unit details' })).toHaveFocus();
  fireEvent.keyDown(dialog, { key: 'Tab', shiftKey: true });
  expect(within(dialog).getByRole('button', { name: 'Close unit details' })).toHaveFocus();
  fireEvent.click(within(dialog).getByRole('button', { name: 'Close unit details' }));
  expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  expect(link).toHaveFocus();
  expect(window.location.href).toBe(location);
  expect(screen.getByRole('combobox', { name: 'Floor' })).toHaveValue('first');
  expect(screen.getByRole('combobox', { name: 'Status' })).toHaveValue('Normal');
  expect(document.body.style.overflow).toBe('');
  fireEvent.click(link);
  fireEvent(screen.getByRole('dialog'), new Event('cancel', { bubbles: false, cancelable: true }));
  expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  fireEvent.click(link);
  view.rerender(<FloorMap map={{ ...map, units: [] }} buildingName="Example building" />);
  expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  expect(document.body.style.overflow).toBe('');
  expect(view.container.querySelector('section.card')).toHaveFocus();
  view.rerender(<FloorMap map={map} buildingName="Example building" />);
  expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
});

test('common-area popup respects private occupancy and modifier-click retains the bookmark link', () => {
  render(<FloorMap map={{ ...map, occupiedUnitIds: null,
    unitStatuses: [{ unitId: 'b', occupancy: null, operationalState: 'OpenIssue' }] }} />);
  const link = screen.getByRole('link', { name: /First floor, B:/ });
  link.addEventListener('click', event => { if (event.ctrlKey) event.preventDefault(); });
  fireEvent.click(link, { ctrlKey: true });
  expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  expect(link).toHaveAttribute('href', unitHref('building', 'b'));
  fireEvent.click(link);
  const dialog = screen.getByRole('dialog', { name: 'Common area B' });
  expect(within(dialog).getByText('Occupancy').nextElementSibling).toHaveTextContent('Not applicable');
  fireEvent.mouseDown(dialog, { clientX: -1, clientY: -1 });
  fireEvent.click(dialog, { clientX: -1, clientY: -1 });
  expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  fireEvent.click(screen.getByRole('link', { name: /Second floor, A:/ }));
  expect(within(screen.getByRole('dialog')).getByText('Occupancy').nextElementSibling).toHaveTextContent('Not shared');
  expect(within(screen.getByRole('dialog')).getByText('Operation').nextElementSibling).toHaveTextContent('Status unavailable');
});

test('visual legend swatches match map fills and hide occupancy for restricted roles', () => {
  const statuses = ['Unavailable', 'UnderMaintenance', 'OpenIssue', 'Normal'] as const;
  const units = statuses.map((_, index) => ({ ...map.units[0], id: `status-${index}`, number: `Unit ${index}` }));
  const data = { ...map, units, unitStatuses: statuses.map((operationalState, index) =>
    ({ unitId: units[index].id, occupancy: 'Occupied' as const, operationalState })) };
  const view = render(<FloorMap map={data} />);
  const legend = screen.getByRole('complementary', { name: 'Map legend' });
  expect(within(legend).getAllByRole('listitem')).toHaveLength(5);
  const labels = ['Unavailable', 'Under maintenance', 'Open issue', 'Occupied'];
  units.forEach((unit, index) => {
    const swatch = within(legend).getByText(labels[index], { exact: true }).closest('li')!.querySelector('.map-legend-swatch')!;
    const rectangle = screen.getByRole('link', { name: new RegExp(`First floor, ${unit.number}:`) }).querySelector('rect')!;
    expect(swatch).toHaveStyle({ backgroundColor: rectangle.getAttribute('fill') });
    expect(swatch).toHaveAttribute('aria-hidden', 'true');
  });
  view.rerender(<FloorMap map={{ ...data, occupiedUnitIds: null,
    unitStatuses: data.unitStatuses.map(status => ({ ...status, occupancy: null })) }} />);
  expect(within(legend).queryByText('Occupied', { exact: true })).not.toBeInTheDocument();
  expect(within(legend).getAllByRole('listitem')).toHaveLength(4);
  expect(screen.getByRole('link', { name: /First floor, Unit 3:/ }).querySelector('rect')).toHaveAttribute('fill', '#e1e6eb');
});

test('floor and status controls filter live data without changing the coordinate system', () => {
  const view = render(<FloorMap map={map} />);
  expect(screen.getAllByRole('link')).toHaveLength(3);
  fireEvent.change(screen.getByRole('combobox', { name: 'Floor' }), { target: { value: 'first' } });
  expect(screen.getAllByRole('group')).toHaveLength(1);
  const bounds = screen.getByRole('group').getAttribute('viewBox');
  fireEvent.change(screen.getByRole('combobox', { name: 'Status' }), { target: { value: 'Normal' } });
  expect(screen.getByRole('link')).toHaveAccessibleName('First floor, A: Occupied; Normal');
  expect(screen.getByRole('group')).toHaveAttribute('viewBox', bounds);
  view.rerender(<FloorMap map={{ ...map, unitStatuses: [{ unitId: 'a', occupancy: 'Occupied', operationalState: 'Unavailable' }] }} />);
  expect(screen.queryByRole('link')).not.toBeInTheDocument();
  expect(screen.getByText('No units match the selected status.')).toBeVisible();
  fireEvent.change(screen.getByRole('combobox', { name: 'Status' }), { target: { value: 'Unavailable' } });
  expect(screen.getByRole('link')).toHaveAccessibleName('First floor, A: Occupied; Unavailable');
  view.rerender(<FloorMap map={{ ...map, floors: [map.floors[1]] }} />);
  expect(screen.getByRole('combobox', { name: 'Floor' })).toHaveValue('');
});

test('focus and hover show a floating pointer tooltip; Escape dismisses it without removing the link', async () => {
  render(<FloorMap map={map} />);
  const link = screen.getByRole('link', { name: 'First floor, A: Occupied; Normal' });
  fireEvent.focus(link);
  expect(screen.getByRole('tooltip')).toHaveTextContent('Area: 12 m²');
  expect(link).toHaveAttribute('aria-describedby', screen.getByRole('tooltip').id);
  fireEvent.scroll(window);
  expect(screen.getByRole('tooltip')).toHaveTextContent('Area: 12 m²');
  fireEvent.mouseEnter(screen.getByRole('link', { name: 'First floor, B: Common area; Open issue' }));
  expect(screen.getByRole('tooltip')).toHaveTextContent('Area: 8 m²');
  fireEvent.focus(link);
  expect(screen.getByRole('tooltip')).toHaveTextContent('Area: 12 m²');
  fireEvent.keyDown(link, { key: 'Escape' });
  expect(screen.queryByRole('tooltip')).not.toBeInTheDocument();
  expect(link).toHaveAttribute('href', unitHref('building', 'a'));
  fireEvent.blur(link);
  fireEvent.mouseEnter(link, { clientX: 100, clientY: 120 });
  expect(screen.getByRole('tooltip')).toHaveStyle({ left: '114px', top: '134px' });
  fireEvent.mouseMove(link, { clientX: 140, clientY: 160 });
  expect(screen.getByRole('tooltip')).toHaveStyle({ left: '154px', top: '174px' });
  fireEvent.mouseMove(link, { clientX: window.innerWidth - 1, clientY: window.innerHeight - 1 });
  expect(parseFloat(screen.getByRole('tooltip').style.left)).toBeLessThan(window.innerWidth);
  expect(parseFloat(screen.getByRole('tooltip').style.top)).toBeLessThan(window.innerHeight);
  fireEvent.mouseLeave(link);
  fireEvent.mouseEnter(screen.getByRole('tooltip'));
  expect(screen.getByRole('tooltip')).toBeVisible();
  fireEvent.mouseLeave(screen.getByRole('tooltip'));
  await waitFor(() => expect(screen.queryByRole('tooltip')).not.toBeInTheDocument());
});

test('unknown status and private occupancy are not turned into healthy or vacant results', () => {
  render(<FloorMap map={{ ...map, occupiedUnitIds: null, unitStatuses: [
    { unitId: 'a', occupancy: null, operationalState: 'Normal' },
    { unitId: 'b', occupancy: null, operationalState: 'OpenIssue' },
  ] }} />);
  expect(screen.queryByRole('option', { name: 'Occupied' })).not.toBeInTheDocument();
  expect(screen.queryByRole('option', { name: 'Vacant' })).not.toBeInTheDocument();
  expect(screen.getByRole('link', { name: 'First floor, A: Occupancy not shared; Normal' })).toBeVisible();
  fireEvent.change(screen.getByRole('combobox', { name: 'Status' }), { target: { value: 'Unknown' } });
  expect(screen.getByRole('link', { name: 'Second floor, A: Occupancy not shared; Status unavailable' })).toBeVisible();
});

test('tooltip fields have bold labels, distinct values and do not infer hidden or missing occupancy', () => {
  const view = render(<FloorMap map={map} />);
  const show = (name: RegExp) => {
    fireEvent.mouseEnter(screen.getByRole('link', { name }));
    return within(screen.getByRole('tooltip'));
  };
  let tip = show(/First floor, A:/);
  for (const [label, value] of [['Area:', '12 m²'], ['Status:', 'Occupied'], ['Maintenance:', 'Normal']]) {
    expect(tip.getByText(label).tagName).toBe('STRONG');
    expect(tip.getByText(label).parentElement).toHaveTextContent(`${label} ${value}`);
  }
  tip = show(/First floor, B:/);
  expect(tip.getByText('Status:').parentElement).toHaveTextContent('Not applicable');
  expect(tip.getByText('Maintenance:').parentElement).toHaveTextContent('Open issue');
  view.rerender(<FloorMap map={{ ...map, occupiedUnitIds: null,
    unitStatuses: [{ unitId: 'a', occupancy: null, operationalState: 'UnderMaintenance' }] }} />);
  tip = show(/First floor, A:/);
  expect(tip.getByText('Status:').parentElement).toHaveTextContent('Not shared');
  expect(tip.getByText('Maintenance:').parentElement).toHaveTextContent('Under maintenance');
  tip = show(/Second floor, A:/);
  expect(tip.getByText('Maintenance:').parentElement).toHaveTextContent('Unknown');
});

test('inventory and embedded maps preserve their static rendering contracts', () => {
  const view = render(<FloorMap map={map} />);
  fireEvent.change(screen.getByRole('combobox', { name: 'Floor' }), { target: { value: 'first' } });
  fireEvent.change(screen.getByRole('combobox', { name: 'Status' }), { target: { value: 'Normal' } });
  view.rerender(<FloorMap map={map} inventory />);
  expect(screen.getAllByRole('img')).toHaveLength(2);
  expect(view.container.querySelectorAll('svg rect')).toHaveLength(3);
  expect(screen.queryByRole('combobox')).not.toBeInTheDocument();
  expect(within(screen.getByRole('table')).getAllByRole('row')).toHaveLength(4);
  view.rerender(<FloorMap map={map} embedded />);
  expect(screen.getAllByRole('img')).toHaveLength(2);
  expect(screen.queryByRole('link')).not.toBeInTheDocument();
});

test('unit details use only scoped map data and preserve zero rooms and missing status', () => {
  const context = {
    api: vi.fn(), profile: { id: 'staff', personId: 'person', roles: [] },
    buildings: [{ id: 'building', name: 'Example building', address: 'Example Lane', contact: '', status: 'Active' as const, version: 'v' }],
    buildingId: 'building', revision: 0, unreadCount: 0, refresh: vi.fn(), download: vi.fn(),
  };
  const view = render(<Application.Provider value={context}><UnitDetail map={map} id="a" /></Application.Provider>);
  expect(screen.getByRole('heading', { name: 'Unit A' })).toBeVisible();
  expect(screen.getByText('Rooms').nextElementSibling).toHaveTextContent('0');
  view.rerender(<Application.Provider value={context}><UnitDetail map={map} id="c" /></Application.Provider>);
  expect(screen.getByText('Operation').nextElementSibling).toHaveTextContent('Status unavailable');
  view.rerender(<Application.Provider value={context}><UnitDetail map={map} id="outside-scope" /></Application.Provider>);
  expect(screen.queryByRole('heading', { name: 'Unit A' })).not.toBeInTheDocument();
  expect(screen.getByRole('link', { name: 'Back to floor map' })).toHaveAttribute('href', '/map?buildingId=building');
});
