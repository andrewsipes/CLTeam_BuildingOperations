import React from 'react';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { Application } from './context';
import { PropertiesPage } from './pages';
import type { BuildingMap, BuildingStatus, Role } from './types';
import type { Mock } from 'vitest';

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
};

function workspace(api: Mock, role: Role = 'BuildingManager', status: BuildingStatus = 'Active') {
  return render(<Application.Provider value={{
    api, profile: { id: 'staff', personId: 'person', roles: [{ id: 'grant', role, buildingId: role === 'Administrator' ? null : 'building' }] },
    buildings: [{ id: 'building', name: 'Synthetic building', address: 'Example Lane',
      contact: 'Office - office@example.invalid', status, version: 'building-version' }],
    buildingId: 'building', revision: 0, unreadCount: 0, refresh: vi.fn(), download: vi.fn(),
  }}><PropertiesPage /></Application.Provider>);
}

test('property inventory displays building metadata, unit type, zero rooms, floor and common areas', async () => {
  workspace(vi.fn().mockResolvedValue(map));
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
  const api = vi.fn().mockResolvedValue(map);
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

test('unit forms offer all four types and submit room count and square-metre area', async () => {
  const api = vi.fn().mockResolvedValue(map);
  workspace(api);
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

test('common-area forms omit apartment-only fields and the unit editor loads persisted attributes', async () => {
  const api = vi.fn().mockResolvedValue(map);
  workspace(api);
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
