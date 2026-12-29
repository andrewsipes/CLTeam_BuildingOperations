import React from 'react';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { Application } from './context';
import { FloorMap, PropertiesPage } from './pages';
import { ApiError } from './api';
import { createWorkspaceCache } from './workspace-cache';
import type { Api, BuildingMap, BuildingStatus, Role } from './types';

const map: BuildingMap = {
  floors: [{ id: 'floor', number: -1, name: 'Basement level', version: 'floor-version' }],
  units: [{
    id: 'unit', buildingId: 'building', floorId: 'floor', number: 'S1', type: 'Storage', rooms: 0,
    area: 12.5, x: 0, y: 0, width: 90, height: 80, isCommonSpace: false, version: 'unit-version',
  }, {
    id: 'common', buildingId: 'building', floorId: 'floor', number: 'Elevator', type: null, rooms: null,
    area: 8, x: 100, y: 0, width: 90, height: 80, isCommonSpace: true, version: 'common-version',
  }],
  occupiedUnitIds: [], openWorkOrderUnitIds: [],
  unitStatuses: [{ unitId: 'unit', occupancy: 'Vacant', operationalState: 'Normal' },
    { unitId: 'common', occupancy: null, operationalState: 'Normal' }],
};

function mapOrInventory(path: string, value = map) {
  return path.startsWith('/buildings/building/units?')
    ? { items: value.units, total: value.units.length, pageNumber: 1, pageSize: 25 } : value;
}

function workspace(api: Api, role: Role = 'BuildingManager', status: BuildingStatus = 'Active', grantBuilding = 'building') {
  return render(<Application.Provider value={{
    api, profile: { id: 'staff', personId: 'person', roles: [{ id: 'grant', role, buildingId: role === 'Administrator' ? null : grantBuilding }] },
    buildings: [{ id: 'building', name: 'Synthetic building', address: 'Example Lane',
      contact: 'Office - office@example.invalid', status, version: 'building-version' }],
    buildingId: 'building', revision: 0, unreadCount: 0, refresh: vi.fn(), download: vi.fn(),
  }}><PropertiesPage /></Application.Provider>);
}

test('property inventory displays building metadata, unit type, zero rooms, floor and common areas', async () => {
  workspace(vi.fn().mockImplementation(async (path: string) => mapOrInventory(path)));
  const inventory = await screen.findByRole('table');
  expect(screen.getByText('Office - office@example.invalid')).toBeVisible();
  expect(screen.getByText('Building status').nextElementSibling).toHaveTextContent('Active');
  expect(within(inventory).getByRole('columnheader', { name: 'Area (m²)' })).toBeVisible();
  const storage = within(inventory).getByRole('row', { name: /S1/ });
  expect(storage).toHaveTextContent('Storage');
  expect(storage).toHaveTextContent('0');
  expect(storage).toHaveTextContent('Basement level');
  const common = within(inventory).getByRole('row', { name: /Elevator/ });
  expect(common).toHaveTextContent('Common area');
  expect(common).toHaveTextContent('Not applicable');
});

test.each(['Active', 'Inactive'] as const)('building forms offer only Active and Inactive and load saved %s status', async status => {
  const api = vi.fn().mockImplementation(async (path: string) => mapOrInventory(path));
  workspace(api, 'Administrator', status);
  const create = within(screen.getByRole('form', { name: 'Create building' }));
  fireEvent.change(create.getByLabelText('Building name'), { target: { value: 'New building' } });
  fireEvent.change(create.getByLabelText('Address'), { target: { value: 'New Lane' } });
  fireEvent.change(create.getByLabelText('Contact'), { target: { value: 'Synthetic reception' } });
  const createStatus = create.getByRole('combobox', { name: 'Status' });
  expect(within(createStatus).getAllByRole('option').map(option => option.textContent)).toEqual(['Active', 'Inactive']);
  expect(createStatus).toHaveValue('Active');
  fireEvent.change(createStatus, { target: { value: 'Inactive' } });
  fireEvent.submit(screen.getByRole('form', { name: 'Create building' }));
  await waitFor(() => expect(api).toHaveBeenCalledWith('/buildings', 'POST', {
    name: 'New building', address: 'New Lane', contact: 'Synthetic reception', status: 'Inactive',
  }));
  const edit = screen.getByRole('form', { name: 'Edit building' });
  expect(within(edit).getByLabelText('Contact')).toHaveValue('Office - office@example.invalid');
  const editStatus = within(edit).getByRole('combobox', { name: 'Status' });
  expect(within(editStatus).getAllByRole('option').map(option => option.textContent)).toEqual(['Active', 'Inactive']);
  expect(editStatus).toHaveValue(status);
  const updatedStatus = status === 'Active' ? 'Inactive' : 'Active';
  fireEvent.change(editStatus, { target: { value: updatedStatus } });
  fireEvent.submit(edit);
  await waitFor(() => expect(api).toHaveBeenCalledWith('/buildings/building', 'PUT', {
    name: 'Synthetic building', address: 'Example Lane', contact: 'Office - office@example.invalid', status: updatedStatus,
  }));
});

test.each<Role>(['Administrator', 'BuildingManager'])('%s unit forms offer all four types and submit room count and square-metre area', async role => {
  const api = vi.fn().mockImplementation(async (path: string) => mapOrInventory(path));
  workspace(api, role);
  const form = screen.getByRole('form', { name: 'Add unit or shared space' });
  await within(form).findByRole('option', { name: 'Basement level' });
  const type = within(form).getByLabelText('Unit type');
  expect(within(type).getAllByRole('option').map(option => option.textContent))
    .toEqual(['Select a unit type', 'Apartment', 'Commercial', 'Storage', 'Parking']);
  fireEvent.change(within(form).getByLabelText('Floor'), { target: { value: 'floor' } });
  fireEvent.change(within(form).getByLabelText('Unit number or common-area label'), { target: { value: 'P1' } });
  fireEvent.change(type, { target: { value: 'Parking' } });
  fireEvent.change(within(form).getByLabelText('Area (m²)'), { target: { value: '12.5' } });
  expect(within(form).getByLabelText('Room count')).toHaveAttribute('min', '0');
  expect(within(form).getByLabelText('Room count')).toHaveAttribute('step', '1');
  fireEvent.submit(form);
  await waitFor(() => expect(api).toHaveBeenCalledWith('/buildings/building/units', 'POST', {
    floorId: 'floor', number: 'P1', type: 'Parking', rooms: 0, area: 12.5,
    x: 0, y: 0, width: 90, height: 90, isCommonSpace: false,
  }));
});

test.each<Role>(['Administrator', 'BuildingManager'])('%s common-area forms omit apartment-only fields and the unit editor loads persisted attributes', async role => {
  const api = vi.fn().mockImplementation(async (path: string) => path.endsWith('/availability')
    ? { unitId: 'unit', isUnavailable: false, reason: null, version: 'availability-version' } : mapOrInventory(path));
  workspace(api, role);
  const form = screen.getByRole('form', { name: 'Add unit or shared space' });
  await within(form).findByRole('option', { name: 'Basement level' });
  fireEvent.click(within(form).getByLabelText('Shared space'));
  expect(within(form).queryByLabelText('Unit type')).not.toBeInTheDocument();
  expect(within(form).queryByLabelText('Room count')).not.toBeInTheDocument();
  fireEvent.change(within(form).getByLabelText('Floor'), { target: { value: 'floor' } });
  fireEvent.change(within(form).getByLabelText('Unit number or common-area label'), { target: { value: 'Roof' } });
  fireEvent.change(within(form).getByLabelText('Area (m²)'), { target: { value: '80' } });
  fireEvent.submit(form);
  await waitFor(() => expect(api).toHaveBeenCalledWith('/buildings/building/units', 'POST', {
    floorId: 'floor', number: 'Roof', type: null, rooms: null, area: 80,
    x: 0, y: 0, width: 90, height: 90, isCommonSpace: true,
  }));
  fireEvent.change(screen.getByLabelText('Unit to edit'), { target: { value: 'unit' } });
  const edit = screen.getByRole('form', { name: 'Edit unit and layout' });
  expect(within(edit).getByLabelText('Updated unit type')).toHaveValue('Storage');
  expect(within(edit).getByLabelText('Updated room count')).toHaveValue(0);
  fireEvent.change(within(edit).getByLabelText('Updated unit type'), { target: { value: 'Commercial' } });
  fireEvent.change(within(edit).getByLabelText('Updated room count'), { target: { value: '2' } });
  fireEvent.submit(edit);
  await waitFor(() => expect(api).toHaveBeenCalledWith('/buildings/building/units/unit', 'PUT', {
    floorId: 'floor', number: 'S1', type: 'Commercial', rooms: 2, area: 12.5,
    x: 0, y: 0, width: 90, height: 80, isCommonSpace: false,
  }));
});

test.each<Role>(['Resident', 'Technician'])('%s cannot see property mutation forms', role => {
  const api = vi.fn();
  workspace(api, role);
  expect(screen.getByRole('alert')).toHaveTextContent('does not have access');
  expect(screen.queryByRole('form')).not.toBeInTheDocument();
  expect(api).not.toHaveBeenCalled();
});

test('a manager assigned to another building cannot see unit creation or request inventory', () => {
  const api = vi.fn();
  workspace(api, 'BuildingManager', 'Active', 'other-building');
  expect(screen.getByRole('alert')).toHaveTextContent('does not have access');
  expect(screen.queryByRole('form', { name: 'Add unit or shared space' })).not.toBeInTheDocument();
  expect(api).not.toHaveBeenCalled();
});

test.each([
  ['Unavailable', 'Unavailable', '#f3a5a5'],
  ['UnderMaintenance', 'Under maintenance', '#a9cbea'],
  ['OpenIssue', 'Open issue', '#f5be72'],
  ['Normal', 'Normal', '#a7d8c4'],
] as const)('map displays %s over occupancy with a readable label and matching inventory', async (state, label, color) => {
  const statuses: BuildingMap = { ...map, unitStatuses: [
    { unitId: 'unit', occupancy: 'Occupied', operationalState: state },
    { unitId: 'common', occupancy: null, operationalState: 'Normal' },
  ] };
  workspace(vi.fn().mockImplementation(async (path: string) => mapOrInventory(path, statuses)));
  const svg = await screen.findByRole('img');
  expect(svg.querySelector('rect')).toHaveAttribute('fill', color);
  expect(svg.querySelector('title')).toHaveTextContent(`S1: Occupied; ${label}`);
  const row = within(await screen.findByRole('table')).getByRole('row', { name: /S1/ });
  expect(row).toHaveTextContent('Occupied');
  expect(within(row).getByRole('cell', { name: label })).toBeVisible();
});

test('a missing unit status is not presented as healthy or vacant', () => {
  render(<FloorMap map={{ ...map, unitStatuses: [] }} inventory />);
  expect(screen.getAllByText('Status unavailable').length).toBeGreaterThan(0);
  expect(screen.queryByRole('cell', { name: 'Vacant' })).not.toBeInTheDocument();
});

test('map labels shrink only when measured text exceeds the unit and reset after updates', () => {
  const original = Object.getOwnPropertyDescriptor(SVGElement.prototype, 'getComputedTextLength');
  Object.defineProperty(SVGElement.prototype, 'getComputedTextLength', {
    configurable: true, value: () => 100,
  });
  try {
    const { rerender } = render(<FloorMap map={map} />);
    const label = screen.getByRole('group').querySelector('.unit-operation');
    expect(label).toHaveAttribute('textLength', '82');
    expect(label).toHaveAttribute('lengthAdjust', 'spacingAndGlyphs');
    expect(label).toHaveTextContent('Normal');
    rerender(<FloorMap map={{ ...map, units: map.units.map(unit => ({ ...unit, width: 120 })) }} />);
    expect(label).not.toHaveAttribute('textLength');
    rerender(<FloorMap map={{ ...map, units: map.units.map(unit => ({ ...unit, width: 5 })) }} />);
    expect(label).toHaveAttribute('textLength', '1');
  } finally {
    if (original) Object.defineProperty(SVGElement.prototype, 'getComputedTextLength', original);
    else Reflect.deleteProperty(SVGElement.prototype, 'getComputedTextLength');
  }
});

test('manager requires a reason and submits only manual availability with its version', async () => {
  const api = vi.fn().mockImplementation(async (path: string) => path.endsWith('/availability')
    ? { unitId: 'unit', isUnavailable: false, reason: null, version: 'availability-version' } : mapOrInventory(path));
  workspace(api);
  await screen.findByRole('table');
  fireEvent.change(screen.getByLabelText('Unit to edit'), { target: { value: 'unit' } });
  const form = await screen.findByRole('form', { name: 'Set unit availability' });
  fireEvent.click(within(form).getByLabelText('Unavailable'));
  const reason = within(form).getByLabelText('Unavailability reason');
  expect(reason).toBeRequired();
  expect(reason).toHaveAttribute('maxLength', '500');
  fireEvent.change(reason, { target: { value: '   ' } });
  fireEvent.submit(form);
  expect(await within(form).findByRole('alert')).toHaveTextContent('Check the highlighted fields.');
  expect(api.mock.calls.some(([, method]) => method === 'PUT')).toBe(false);
  fireEvent.change(reason, { target: { value: ' Synthetic refurbishment ' } });
  fireEvent.submit(form);
  await waitFor(() => expect(api).toHaveBeenCalledWith('/buildings/building/units/unit/availability', 'PUT', {
    isUnavailable: true, reason: 'Synthetic refurbishment', version: 'availability-version',
  }));
  expect(within(form).queryByLabelText('Occupancy')).not.toBeInTheDocument();
});

test('availability conflicts retain the draft; explicit reload obtains the version before clearing', async () => {
  let version = 'v1';
  const api = vi.fn().mockImplementation(async (path: string, method?: string) => {
    if (method === 'PUT') throw new ApiError(409, 'Unit changed. Reload before saving.');
    return path.endsWith('/availability')
      ? { unitId: 'unit', isUnavailable: true, reason: 'Saved reason', version } : mapOrInventory(path);
  });
  const cache = createWorkspaceCache();
  cache.activate('manager:building');
  workspace(cache.forScope('manager:building', api));
  await screen.findByRole('table');
  fireEvent.change(screen.getByLabelText('Unit to edit'), { target: { value: 'unit' } });
  const form = await screen.findByRole('form', { name: 'Set unit availability' });
  fireEvent.change(within(form).getByLabelText('Unavailability reason'), { target: { value: 'Unsaved reason' } });
  fireEvent.submit(form);
  expect(await within(form).findByRole('alert')).toHaveTextContent('Unit changed.');
  expect(within(form).getByLabelText('Unavailability reason')).toHaveValue('Unsaved reason');
  version = 'v2';
  fireEvent.click(screen.getByRole('button', { name: 'Reload availability (discard unsaved changes)' }));
  await waitFor(() => expect(screen.getByLabelText('Unavailability reason')).toHaveValue('Saved reason'));
  const reloaded = screen.getByRole('form', { name: 'Set unit availability' });
  fireEvent.click(within(reloaded).getByLabelText('Unavailable'));
  expect(within(reloaded).getByLabelText('Unavailability reason')).toBeDisabled();
  fireEvent.submit(reloaded);
  await waitFor(() => expect(api).toHaveBeenCalledWith('/buildings/building/units/unit/availability', 'PUT', {
    isUnavailable: false, reason: null, version: 'v2',
  }));
});

test('failed availability read cannot masquerade as available and can be retried', async () => {
  let failed = true;
  const api = vi.fn().mockImplementation(async (path: string) => {
    if (!path.endsWith('/availability')) return mapOrInventory(path);
    if (failed) throw new ApiError(503, 'Availability lookup unavailable.');
    return { unitId: 'unit', isUnavailable: false, reason: null, version: 'v1' };
  });
  workspace(api);
  await screen.findByRole('table');
  fireEvent.change(screen.getByLabelText('Unit to edit'), { target: { value: 'unit' } });
  expect(await screen.findByRole('alert')).toHaveTextContent('Availability lookup unavailable.');
  expect(screen.queryByRole('form', { name: 'Set unit availability' })).not.toBeInTheDocument();
  failed = false;
  fireEvent.click(screen.getByRole('button', { name: 'Reload availability (discard unsaved changes)' }));
  expect(await screen.findByRole('form', { name: 'Set unit availability' })).toBeVisible();
});

test('a pending availability write blocks duplicate saves and discard/reload', async () => {
  const pending = Promise.withResolvers<unknown>();
  const api = vi.fn().mockImplementation(async (path: string, method?: string) => method === 'PUT'
    ? pending.promise : path.endsWith('/availability')
      ? { unitId: 'unit', isUnavailable: false, reason: null, version: 'v1' } : mapOrInventory(path));
  workspace(api);
  await screen.findByRole('table');
  fireEvent.change(screen.getByLabelText('Unit to edit'), { target: { value: 'unit' } });
  const form = await screen.findByRole('form', { name: 'Set unit availability' });
  fireEvent.submit(form);
  await waitFor(() => expect(form).toHaveAttribute('aria-busy', 'true'));
  expect(within(form).getByRole('button', { name: 'Reload availability (discard unsaved changes)' })).toBeDisabled();
  fireEvent.submit(form);
  expect(api.mock.calls.filter(([, method]) => method === 'PUT')).toHaveLength(1);
  pending.resolve({});
  await waitFor(() => expect(form).toHaveAttribute('aria-busy', 'false'));
});

test('administrator without a building-manager role cannot edit availability', async () => {
  const api = vi.fn().mockImplementation(async (path: string) => mapOrInventory(path));
  workspace(api, 'Administrator');
  await screen.findByRole('table');
  fireEvent.change(screen.getByLabelText('Unit to edit'), { target: { value: 'unit' } });
  expect(screen.getByRole('form', { name: 'Edit unit and layout' })).toBeInTheDocument();
  expect(screen.queryByLabelText('Layout object')).not.toBeInTheDocument();
  expect(screen.queryByRole('form', { name: 'Set unit availability' })).not.toBeInTheDocument();
  expect(api.mock.calls.some(([path]) => path.endsWith('/availability'))).toBe(false);
});
