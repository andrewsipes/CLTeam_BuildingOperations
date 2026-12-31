import React, { useState } from 'react';
import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { Application, canVisit, permits, readsBuilding } from './context';
import { ApiError } from './api';
import { BillingPage, StatementView } from './billing';
import { availableTransitions, MaintenancePage, WorkOrderPage } from './maintenance';
import { AdministrationPage, AnnouncementsPage, BuildingMapPage, PropertiesPage, ResidentsPage, SettingsPage } from './pages';
import { BuildingMap, Profile, Role, WorkOrder, WorkStatus } from './types';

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

const profile = (role: Role): Profile => ({
  id: role, personId: 'person', roles: [{ id: 'grant', role, buildingId: role === 'Administrator' ? null : 'building' }],
});
const work: WorkOrder = {
  id: 'repair', version: 'version', buildingId: 'building', unitId: 'unit', title: 'Repair',
  description: 'Synthetic repair', status: 'Resolved', priority: 'Normal', dueAt: '2026-12-01',
  reportedBy: 'Resident', technicianId: 'Technician', slaBreached: false,
};
function workspace(children: React.ReactNode, api: import('vitest').Mock, role: Role, overrides: Partial<Profile> = {}) {
  function Workspace() {
    const [revision, setRevision] = useState(0);
    return <Application.Provider value={{
      api, profile: { ...profile(role), ...overrides }, buildings: [{ id: 'building', name: 'Synthetic building', address: 'Example', version: '' }],
      buildingId: 'building', revision, unreadCount: 0, refresh: () => setRevision(r => r + 1), download: vi.fn(),
    }}>{children}</Application.Provider>;
  }
  return render(<Workspace />);
}
async function selectDirectoryContact(name: string, group: 'Management' | 'Residents' = 'Residents') {
  const contacts = within(screen.getByRole('region', { name: group }));
  const selector = contacts.getByRole('combobox', { name: `Select ${group.toLowerCase()} contact` });
  const option = await within(selector).findByRole('option', { name: label => label.startsWith(`${name} · `) });
  fireEvent.change(selector, { target: { value: option.getAttribute('value') } });
  return contacts;
}
async function openDirectoryContact(name: string, group: 'Management' | 'Residents' = 'Residents', action: 'View' | 'Edit' = 'View') {
  const contacts = await selectDirectoryContact(name, group);
  await act(async () => { fireEvent.click(contacts.getByRole('button', { name: action })); });
}
test.each([
  ['Create person', 'Administrator', '/people'],
  ['Create building person', 'BuildingManager', '/buildings/building/people'],
  ['Move in a new resident', 'BuildingManager', '/buildings/building/residents'],
] as const)('%s requires email and phone and does not provision access', async (title, role, path) => {
  const api = vi.fn(async (requestPath: string, method?: string) => method === 'POST'
    ? { id: 'created', displayName: 'Contact example', personId: 'created' }
    : requestPath.endsWith('/map') ? { units: [{ id: 'unit', number: '101' }], floors: [] }
      : { items: [], total: 0 });
  workspace(role === 'Administrator' ? <AdministrationPage /> : <ResidentsPage />, api, role);
  if (role === 'Administrator') fireEvent.click(screen.getByText('Add a contact'));
  const form = await screen.findByRole('form', { name: title });
  const email = within(form).getByLabelText('Email');
  const phone = within(form).getByLabelText('Phone');
  expect(email).toBeRequired();
  expect(phone).toBeRequired();
  expect(email).toHaveAttribute('type', 'email');
  expect(phone).toHaveAttribute('type', 'tel');
  expect(email).toBeInvalid();
  expect(phone).toBeInvalid();
  fireEvent.change(email, { target: { value: 'contact@example.invalid' } });
  fireEvent.change(phone, { target: { value: '+1 202-555-0100' } });
  expect(email).toBeValid();
  expect(phone).toBeValid();
  const name = form.querySelector('input[name="name"], input[name="displayName"]')!;
  fireEvent.change(name, { target: { value: 'Contact example' } });
  if (title === 'Move in a new resident') {
    const unit = within(form).getByLabelText('Residential unit');
    await within(unit).findByRole('option', { name: '101' });
    fireEvent.change(unit, { target: { value: 'unit' } });
    fireEvent.change(within(form).getByLabelText('Household name'), { target: { value: 'Synthetic household' } });
    fireEvent.change(within(form).getByLabelText('Lease end (exclusive)'), { target: { value: '2091-01-01' } });
    fireEvent.change(within(form).getByLabelText('Monthly rent'), { target: { value: '1000' } });
    fireEvent.change(within(form).getByLabelText('Currency code'), { target: { value: 'EUR' } });
  }
  expect(form).toBeValid();
  fireEvent.submit(form);
  await waitFor(() => expect(api).toHaveBeenCalledWith(path, 'POST', expect.objectContaining({
    displayName: 'Contact example', email: 'contact@example.invalid', phone: '+1 202-555-0100',
  })));
  expect(api.mock.calls.filter(([, method]) => method === 'POST')).toHaveLength(1);
});

test.each(['Administrator', 'BuildingManager'] as const)('%s edits person contacts independently using the current version', async role => {
  const person = { id: 'contact-person', displayName: 'Accountless member',
    email: 'member@example.invalid', phone: '+1 202-555-0100', version: 'person-version' };
  const api = vi.fn(async (path: string, method?: string) => method === 'PUT' ? person
    : path.endsWith('/map') ? { units: [], floors: [] }
      : path === '/people/contact-person' ? person
      : path.includes('group=management') ? { items: [], total: 0, pageSize: 5 }
      : path.includes('/people') ? { items: [person], total: 1 } : { items: [], total: 0 });
  workspace(role === 'Administrator' ? <AdministrationPage /> : <ResidentsPage />, api, role);
  if (role === 'Administrator') {
    await openDirectoryContact('Accountless member', 'Residents', 'Edit');
  }
  else {
    const selector = await screen.findByLabelText('Person to update');
    await within(selector).findByRole('option', { name: person.displayName });
    fireEvent.change(selector, { target: { value: person.id } });
  }
  const form = await screen.findByRole('form', { name: `Update contact details for ${person.displayName}` });
  expect(within(form).getByLabelText('Email')).toHaveValue(person.email);
  expect(within(form).getByLabelText('Phone')).toHaveValue(person.phone);
  fireEvent.change(within(form).getByLabelText('Email'), { target: { value: 'updated@example.invalid' } });
  fireEvent.submit(form);
  await waitFor(() => expect(api).toHaveBeenCalledWith(
    role === 'Administrator' ? '/people/contact-person' : '/buildings/building/people/contact-person',
    'PUT', { displayName: person.displayName, email: 'updated@example.invalid', phone: person.phone, version: person.version }));
  expect(api.mock.calls.filter(([, method]) => method === 'PUT')).toHaveLength(1);
});

test('resident contact view uses only authorized people results and exposes no contact editor', async () => {
  const api = vi.fn(async (path: string) => path.endsWith('/map') ? { units: [], floors: [] } : path.includes('/people')
    ? { items: [{ id: 'person', displayName: 'Current resident', email: 'self@example.invalid', phone: '+1 202-555-0100', version: 'v1' }], total: 1 }
    : { items: [], total: 0 });
  workspace(<ResidentsPage />, api, 'Resident');
  expect(await screen.findByRole('cell', { name: 'self@example.invalid' })).toBeVisible();
  expect(screen.queryByRole('form', { name: /contact details|Create building person|Move in/ })).not.toBeInTheDocument();
  expect(api.mock.calls.some(([path]) => path.startsWith('/people'))).toBe(false);
});

describe('selected-contact directory', () => {
  const people = Array.from({ length: 7 }, (_, index) => ({
    id: `contact-${index}`, displayName: `Contact ${index}`, email: `contact+${index}@example.invalid`,
    phone: '+12025550100', version: 'AAAAAAAAAAE=', isOwner: index === 0, isResident: true, account: null,
  }));
  function directoryApi() {
    return vi.fn().mockImplementation(async (path: string) => {
      if (path.startsWith('/people?')) {
        const url = new URL(path, 'http://example.invalid');
        const search = url.searchParams.get('q') || '';
        const page = Number(url.searchParams.get('page'));
        const pageSize = Number(url.searchParams.get('pageSize'));
        const matches = (url.searchParams.get('group') === 'management' ? people.slice(0, 1) : people)
          .filter(person => `${person.displayName} ${person.email}`.includes(search));
        return { items: matches.slice((page - 1) * pageSize, page * pageSize), total: matches.length, pageSize, page };
      }
      const person = people.find(person => path === `/people/${person.id}`);
      if (person) return person;
      throw new Error(`Unexpected request: ${path}`);
    });
  }
  test('stacked searchable dropdown modules open one contact only after View without loading unrelated forms', async () => {
    const api = directoryApi();
    workspace(<AdministrationPage />, api, 'Administrator', { localAccountsEnabled: true });
    const management = within(screen.getByRole('region', { name: 'Management' }));
    const residents = within(screen.getByRole('region', { name: 'Residents' }));
    expect(await management.findByRole('option', { name: /^Contact 0 ·/ })).toBeInTheDocument();
    expect(await residents.findAllByRole('option', { name: /^Contact/ })).toHaveLength(7);
    expect(management.getByRole('button', { name: 'Previous' })).toBeDisabled();
    expect(residents.getByRole('button', { name: 'Previous' })).toBeDisabled();
    expect(management.getByText('Page 1 of 1')).toBeVisible();
    expect(residents.getByText('Page 1 of 1')).toBeVisible();
    expect(screen.getByRole('region', { name: 'Management' }).compareDocumentPosition(
      screen.getByRole('region', { name: 'Residents' })) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    expect(management.getByRole('button', { name: 'View' })).toBeDisabled();
    expect(residents.getByRole('button', { name: 'Edit' })).toBeDisabled();
    expect(management.getByRole('searchbox').compareDocumentPosition(
      management.getByLabelText('Select management contact')) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    expect(screen.queryByRole('region', { name: 'Selected contact' })).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Add a contact' }).compareDocumentPosition(
      screen.getByRole('region', { name: 'Management' })) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    expect(screen.queryByRole('form', { name: 'Create person' })).not.toBeInTheDocument();
    expect(screen.queryByRole('form', { name: /Create local login|Connect Entra|Update contact/ })).not.toBeInTheDocument();
    await selectDirectoryContact('Contact 0', 'Management');
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(api).not.toHaveBeenCalledWith('/people/contact-0');
    fireEvent.click(management.getByRole('button', { name: 'View' }));
    expect(screen.getByRole('dialog')).toBeInTheDocument();
    const details = within(await screen.findByRole('region', { name: 'Selected contact' }));
    expect(await details.findByText('No login account')).toBeVisible();
    expect(details.getByText(/Ownership does not grant application access/)).toBeVisible();
    expect(details.queryByRole('form', { name: /Update contact/ })).not.toBeInTheDocument();
    expect(management.getByLabelText('Select management contact')).toHaveValue('contact-0');
    expect(residents.getByLabelText('Select residents contact')).toHaveValue('');
    expect(details.queryByRole('button', { name: 'Manage roles' })).not.toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Close contact' }));
    expect(screen.queryByRole('region', { name: 'Selected contact' })).not.toBeInTheDocument();
    expect(management.getByRole('button', { name: 'View' })).toHaveFocus();
    expect(api.mock.calls.some(([path]) => path.startsWith('/accounts') || path === '/people?page=1&pageSize=100')).toBe(false);
  });
  test.each(['Management', 'Residents'] as const)('Edit in %s opens the selected form directly and restores focus on close', async group => {
    const api = directoryApi();
    workspace(<AdministrationPage />, api, 'Administrator');
    const name = group === 'Management' ? 'Contact 0' : 'Contact 1';
    await openDirectoryContact(name, group, 'Edit');
    const dialog = within(screen.getByRole('dialog'));
    const form = await dialog.findByRole('form', { name: `Update contact details for ${name}` });
    expect(within(form).getByLabelText('Email')).toBeRequired();
    expect(within(form).getByLabelText('Phone')).toBeRequired();
    expect(within(form).getByLabelText('Updated display name')).toHaveValue(name);
    fireEvent.click(dialog.getByRole('button', { name: 'Close contact' }));
    expect(within(screen.getByRole('region', { name: group })).getByRole('button', { name: 'Edit' })).toHaveFocus();
    expect(api.mock.calls.some(([, method]) => method)).toBe(false);
  });
  test('search, empty results and failures clear or disable only that module selection', async () => {
    const pending = Promise.withResolvers<{ items: typeof people; total: number; pageSize: number }>();
    const original = directoryApi();
    const api = vi.fn().mockImplementation((path: string) => {
      if (path.includes('q=missing&')) return pending.promise;
      if (path.includes('q=broken&')) return Promise.reject(new ApiError(503, 'Residents lookup failed.'));
      return original(path);
    });
    workspace(<AdministrationPage />, api, 'Administrator');
    const management = await selectDirectoryContact('Contact 0', 'Management');
    const residents = await selectDirectoryContact('Contact 1');
    fireEvent.change(residents.getByRole('searchbox'), { target: { value: 'missing' } });
    fireEvent.submit(residents.getByRole('form'));
    try {
      expect(residents.getByLabelText('Select residents contact')).toBeDisabled();
      expect(residents.getByRole('button', { name: 'View' })).toBeDisabled();
      expect(residents.getByRole('button', { name: 'Edit' })).toBeDisabled();
      expect(management.getByLabelText('Select management contact')).toHaveValue('contact-0');
      expect(management.getByRole('button', { name: 'View' })).toBeEnabled();
    } finally { await act(async () => { pending.resolve({ items: [], total: 0, pageSize: 5 }); }); }
    expect(await residents.findByText('No matching contacts.')).toBeVisible();
    expect(residents.getByRole('button', { name: 'Edit' })).toBeDisabled();
    fireEvent.click(residents.getByRole('button', { name: 'Clear search' }));
    expect(await residents.findByRole('option', { name: /^Contact 1 ·/ })).toBeInTheDocument();
    expect(residents.getByLabelText('Select residents contact')).toHaveValue('');
    await selectDirectoryContact('Contact 6');
    fireEvent.change(residents.getByRole('searchbox'), { target: { value: 'broken' } });
    fireEvent.submit(residents.getByRole('form'));
    expect(await residents.findByRole('alert')).toHaveTextContent('Residents lookup failed.');
    expect(residents.queryByText('No matching contacts.')).not.toBeInTheDocument();
    expect(residents.getByLabelText('Select residents contact')).toBeDisabled();
    expect(management.getByLabelText('Select management contact')).toHaveValue('contact-0');
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  });
  test('duplicate names use distinct email labels and contact IDs for the edit target', async () => {
    const twins = people.slice(1, 3).map(person => ({ ...person, displayName: 'Shared name' }));
    const original = directoryApi();
    const api = vi.fn().mockImplementation((path: string) => {
      if (path.includes('group=residents')) return Promise.resolve({ items: twins, total: 2, pageSize: 5 });
      return Promise.resolve(twins.find(person => path === `/people/${person.id}`) || original(path));
    });
    workspace(<AdministrationPage />, api, 'Administrator');
    const residents = within(screen.getByRole('region', { name: 'Residents' }));
    const selector = residents.getByLabelText('Select residents contact');
    await within(selector).findByRole('option', { name: 'Shared name · contact+2@example.invalid' });
    fireEvent.change(selector, { target: { value: 'contact-2' } });
    fireEvent.click(residents.getByRole('button', { name: 'Edit' }));
    const form = await screen.findByRole('form', { name: 'Update contact details for Shared name' });
    expect(within(form).getByLabelText('Email')).toHaveValue('contact+2@example.invalid');
    expect(api).toHaveBeenCalledWith('/people/contact-2');
    expect(api).not.toHaveBeenCalledWith('/people/contact-1');
  });
  test('the top creation button opens a labelled dialog and Escape discards its draft and restores focus', async () => {
    const api = directoryApi();
    workspace(<AdministrationPage />, api, 'Administrator');
    await screen.findByRole('option', { name: /^Contact 1 ·/ });
    const add = screen.getByRole('button', { name: 'Add a contact' });
    fireEvent.click(add);
    const dialog = screen.getByRole('dialog', { name: 'Add a contact' });
    expect(within(dialog).getByRole('heading', { name: 'Add a contact' })).toHaveFocus();
    expect(document.body.style.overflow).toBe('hidden');
    fireEvent.change(within(dialog).getByLabelText('Display name'), { target: { value: 'Unsaved contact' } });
    fireEvent(dialog, new Event('cancel', { cancelable: true }));
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(add).toHaveFocus();
    expect(document.body.style.overflow).toBe('');
    fireEvent.click(add);
    expect(within(screen.getByRole('dialog')).getByLabelText('Display name')).toHaveValue('');
    fireEvent.click(screen.getByRole('button', { name: 'Cancel contact creation' }));
    expect(add).toHaveFocus();
    expect(api.mock.calls.some(([, method]) => method === 'POST')).toBe(false);
  });
  test('creation errors retain dialog values and saving cannot be dismissed or submitted twice', async () => {
    const pending = Promise.withResolvers<(typeof people)[number]>();
    const original = directoryApi();
    let rejected = false;
    const api = vi.fn().mockImplementation((path: string, method?: string) => {
      if (method === 'POST') {
        if (!rejected) { rejected = true; return Promise.reject(new ApiError(409, 'Contact could not be created.')); }
        return pending.promise;
      }
      return original(path);
    });
    workspace(<AdministrationPage />, api, 'Administrator');
    await screen.findByRole('option', { name: /^Contact 1 ·/ });
    fireEvent.click(screen.getByRole('button', { name: 'Add a contact' }));
    const dialog = within(screen.getByRole('dialog', { name: 'Add a contact' }));
    fireEvent.change(dialog.getByLabelText('Display name'), { target: { value: 'New contact' } });
    fireEvent.change(dialog.getByLabelText('Email'), { target: { value: 'new@example.invalid' } });
    fireEvent.change(dialog.getByLabelText('Phone'), { target: { value: '+12025550100' } });
    fireEvent.submit(dialog.getByRole('form'));
    expect(await dialog.findByRole('alert')).toHaveTextContent('Contact could not be created.');
    expect(dialog.getByLabelText('Email')).toHaveValue('new@example.invalid');
    fireEvent.submit(dialog.getByRole('form'));
    await dialog.findByRole('button', { name: 'Working...' });
    try {
      await waitFor(() => expect(dialog.getByRole('button', { name: 'Cancel contact creation' })).toBeDisabled());
      fireEvent(screen.getByRole('dialog'), new Event('cancel', { cancelable: true }));
      fireEvent.submit(dialog.getByRole('form'));
      expect(screen.getByRole('dialog', { name: 'Add a contact' })).toBeInTheDocument();
      expect(api.mock.calls.filter(([, method]) => method === 'POST')).toHaveLength(2);
    } finally { await act(async () => { pending.resolve(people[0]); }); }
    expect(await screen.findByRole('dialog', { name: 'Contact 0' })).toBeInTheDocument();
    expect(screen.getAllByRole('dialog')).toHaveLength(1);
    fireEvent.click(screen.getByRole('button', { name: 'Close contact' }));
    expect(screen.getByRole('button', { name: 'Add a contact' })).toHaveFocus();
  });
  test('Tab and Shift+Tab wrap inside the contact dialog instead of reaching the background', async () => {
    const rect = new DOMRect(0, 0, 10, 10);
    const boxes = Object.assign([rect], { item: (index: number) => index === 0 ? rect : null });
    const geometry = vi.spyOn(HTMLElement.prototype, 'getClientRects').mockReturnValue(boxes);
    try {
      workspace(<AdministrationPage />, directoryApi(), 'Administrator');
      await screen.findByRole('option', { name: /^Contact 1 ·/ });
      fireEvent.click(screen.getByRole('button', { name: 'Add a contact' }));
      const dialog = within(screen.getByRole('dialog'));
      const first = dialog.getByRole('button', { name: 'Cancel contact creation' });
      const last = dialog.getByRole('button', { name: 'Create contact' });
      last.focus();
      fireEvent.keyDown(last, { key: 'Tab' });
      expect(first).toHaveFocus();
      fireEvent.keyDown(first, { key: 'Tab', shiftKey: true });
      expect(last).toHaveFocus();
      const heading = dialog.getByRole('heading', { name: 'Add a contact' });
      heading.focus();
      fireEvent.keyDown(heading, { key: 'Tab', shiftKey: true });
      expect(last).toHaveFocus();
    } finally { geometry.mockRestore(); }
  });
  test('small contact groups fit one server page and encoded search distinguishes no match', async () => {
    const api = directoryApi();
    workspace(<AdministrationPage />, api, 'Administrator');
    const residents = within(screen.getByRole('region', { name: 'Residents' }));
    await openDirectoryContact('Contact 6');
    expect(await screen.findByRole('heading', { name: 'Contact 6' })).toBeVisible();
    fireEvent.click(screen.getByRole('button', { name: 'Close contact' }));
    fireEvent.change(residents.getByLabelText('Search residents contacts'), { target: { value: '  contact+6@example.invalid  ' } });
    fireEvent.submit(residents.getByRole('form', { name: 'Search residents' }));
    await residents.findByText('1 contact');
    expect(api).toHaveBeenCalledWith('/people?group=residents&q=contact%2B6%40example.invalid&sort=name&page=1&pageSize=25');
    fireEvent.change(residents.getByLabelText('Search residents contacts'), { target: { value: 'missing' } });
    fireEvent.submit(residents.getByRole('form', { name: 'Search residents' }));
    expect(await residents.findByText('No matching contacts.')).toBeVisible();
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    fireEvent.click(residents.getByRole('button', { name: 'Clear search' }));
    expect(await residents.findAllByRole('option', { name: /^Contact/ })).toHaveLength(7);
  });
  test('late detail responses cannot replace a newly selected contact or leak their draft values', async () => {
    const delayed = Promise.withResolvers<(typeof people)[number]>();
    const original = directoryApi();
    const api = vi.fn().mockImplementation((path: string) => path === '/people/contact-0' ? delayed.promise : original(path));
    workspace(<AdministrationPage />, api, 'Administrator');
    await openDirectoryContact('Contact 0');
    expect(screen.getByText('Loading contact details...')).toBeVisible();
    fireEvent.click(screen.getByRole('button', { name: 'Close contact' }));
    await openDirectoryContact('Contact 1');
    fireEvent.click(await screen.findByRole('button', { name: 'Edit contact details for Contact 1' }));
    const form = within(await screen.findByRole('form', { name: 'Update contact details for Contact 1' }));
    fireEvent.change(form.getByLabelText('Email'), { target: { value: 'unsaved@example.invalid' } });
    delayed.resolve(people[0]);
    await waitFor(() => expect(form.getByLabelText('Email')).toHaveValue('unsaved@example.invalid'));
    fireEvent.click(screen.getByRole('button', { name: 'Close contact' }));
    await openDirectoryContact('Contact 2');
    fireEvent.click(await screen.findByRole('button', { name: 'Edit contact details for Contact 2' }));
    expect(within(screen.getByRole('form', { name: 'Update contact details for Contact 2' })).getByLabelText('Email')).toHaveValue(people[2].email);
  });
  test('refresh clears a contact removed from the group without requiring page navigation', async () => {
    const original = directoryApi();
    let shrink = false;
    const api = vi.fn().mockImplementation(async (path: string) => {
      if (shrink && path.includes('group=residents')) {
        return { items: path.includes('page=2&') ? [] : people.slice(0, 5), total: 5, pageSize: 5 };
      }
      return original(path);
    });
    workspace(<AdministrationPage />, api, 'Administrator');
    const residents = within(screen.getByRole('region', { name: 'Residents' }));
    await openDirectoryContact('Contact 6');
    await screen.findByRole('heading', { name: 'Contact 6' });
    shrink = true;
    fireEvent.click(screen.getByRole('button', { name: 'Refresh contact' }));
    expect(await residents.findByText('5 contacts')).toBeVisible();
    expect(residents.getAllByRole('option', { name: /^Contact/ })).toHaveLength(5);
    expect(residents.getByLabelText('Select residents contact')).toHaveValue('');
    expect(residents.getByRole('button', { name: 'View' })).toBeDisabled();
    expect(screen.getByRole('heading', { name: 'Contact 6' })).toBeVisible();
    fireEvent.click(screen.getByRole('button', { name: 'Close contact' }));
    expect(screen.getByRole('button', { name: 'Add a contact' })).toHaveFocus();
  });
  test('failed list and detail reads are retryable, never treated as missing contacts or missing accounts', async () => {
    const original = directoryApi();
    let listFailed = false; let detailFailed = false;
    const api = vi.fn().mockImplementation(async (path: string) => {
      if (path.includes('group=management') && !listFailed) { listFailed = true; throw new ApiError(503, 'Management lookup failed.'); }
      if (path === '/people/contact-1' && !detailFailed) { detailFailed = true; throw new ApiError(503, 'Contact lookup failed.'); }
      return original(path);
    });
    workspace(<AdministrationPage />, api, 'Administrator', { localAccountsEnabled: true });
    const management = within(screen.getByRole('region', { name: 'Management' }));
    expect(await management.findByRole('alert')).toHaveTextContent('Management lookup failed.');
    expect(management.queryByText('No contacts in this group.')).not.toBeInTheDocument();
    fireEvent.click(management.getByRole('button', { name: 'Retry management contacts' }));
    expect(await management.findByRole('option', { name: /^Contact 0 ·/ })).toBeInTheDocument();
    await openDirectoryContact('Contact 1');
    const details = within(screen.getByRole('region', { name: 'Selected contact' }));
    expect(await details.findByRole('alert')).toHaveTextContent('Contact lookup failed.');
    expect(details.queryByText('No login account')).not.toBeInTheDocument();
    expect(details.queryByRole('button', { name: 'Create local login' })).not.toBeInTheDocument();
    fireEvent.click(details.getByRole('button', { name: 'Refresh contact' }));
    expect(await details.findByText('No login account')).toBeVisible();
  });
  test('a rejected contact edit preserves entered values, reports the conflict and can reload the current version', async () => {
    const original = directoryApi();
    let detailReads = 0;
    const api = vi.fn().mockImplementation(async (path: string, method?: string) => {
      if (method === 'PUT') throw new ApiError(409, 'Contact changed. Refresh before saving again.');
      if (path === '/people/contact-1' && detailReads++ > 0) return { ...people[1], version: 'AAAAAAAAAAI=', email: 'current@example.invalid' };
      return original(path);
    });
    workspace(<AdministrationPage />, api, 'Administrator');
    await openDirectoryContact('Contact 1', 'Residents', 'Edit');
    const form = within(await screen.findByRole('form', { name: 'Update contact details for Contact 1' }));
    fireEvent.change(form.getByLabelText('Email'), { target: { value: 'edited@example.invalid' } });
    fireEvent.submit(form.getByRole('button', { name: 'Save' }).closest('form')!);
    expect(await form.findByRole('alert')).toHaveTextContent('Contact changed.');
    expect(form.getByLabelText('Email')).toHaveValue('edited@example.invalid');
    fireEvent.click(screen.getByRole('button', { name: 'Refresh contact' }));
    await waitFor(() => expect(within(screen.getByRole('form', { name: 'Update contact details for Contact 1' })).getByLabelText('Email')).toHaveValue('current@example.invalid'));
    expect(api).toHaveBeenCalledWith('/people/contact-1', 'PUT', expect.objectContaining({ version: people[1].version }));
  });
  test('contact pages load on demand and a later page failure clears selection until retry', async () => {
    const many = Array.from({ length: 107 }, (_, i) => ({ ...people[0], id: `many-${i}`, displayName: `Many ${i}` }));
    let failed = true;
    const api = vi.fn(async (path: string) => {
      const url = new URL(path, 'http://example.invalid');
      if (url.searchParams.get('group') === 'management') return { items: [], total: 0 };
      const page = Number(url.searchParams.get('page'));
      if (page === 2 && failed) throw new ApiError(503, 'Remaining contacts could not load.');
      const pageSize = Number(url.searchParams.get('pageSize'));
      return { items: many.slice((page - 1) * pageSize, page * pageSize), total: many.length, pageSize, page };
    });
    workspace(<AdministrationPage />, api, 'Administrator');
    const residents = within(screen.getByRole('region', { name: 'Residents' }));
    await residents.findByRole('option', { name: /^Many 24 ·/ });
    expect(residents.queryByRole('option', { name: /^Many 25 ·/ })).not.toBeInTheDocument();
    expect(api.mock.calls.some(([path]) => path.includes('page=2&'))).toBe(false);
    fireEvent.click(residents.getByRole('button', { name: 'Next' }));
    expect(await residents.findByRole('alert')).toHaveTextContent('Remaining contacts could not load.');
    expect(residents.getByLabelText('Select residents contact')).toBeDisabled();
    expect(residents.queryByRole('option', { name: /^Many/ })).not.toBeInTheDocument();
    failed = false;
    fireEvent.click(residents.getByRole('button', { name: 'Retry residents contacts' }));
    await residents.findByRole('option', { name: /^Many 25 ·/ });
    expect(residents.getAllByRole('option', { name: /^Many/ })).toHaveLength(25);
    expect(residents.getByLabelText('Select residents contact')).toBeEnabled();
    expect(residents.getByText('Page 2 of 5')).toBeVisible();
  });
  test('delete requires confirmation, submits one versioned request and closes only on success', async () => {
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false);
    const pending = Promise.withResolvers<void>();
    const original = directoryApi();
    let deleted = false;
    const api = vi.fn().mockImplementation((path: string, method?: string) => {
      if (method === 'DELETE') return pending.promise.then(() => { deleted = true; });
      if (deleted && path.startsWith('/people?')) return Promise.resolve({ items: [], total: 0 });
      return original(path);
    });
    try {
      workspace(<AdministrationPage />, api, 'Administrator');
      await openDirectoryContact('Contact 1', 'Residents', 'Edit');
      const dialog = within(screen.getByRole('dialog'));
      const remove = dialog.getByRole('button', { name: 'Delete contact' });
      fireEvent.click(remove);
      expect(api.mock.calls.some(([, method]) => method === 'DELETE')).toBe(false);
      confirm.mockReturnValue(true);
      fireEvent.click(remove); fireEvent.click(remove);
      expect(confirm).toHaveBeenLastCalledWith(expect.stringContaining('history is kept'));
      expect(api.mock.calls.filter(([, method]) => method === 'DELETE')).toHaveLength(1);
      expect(api).toHaveBeenCalledWith('/people/contact-1', 'DELETE', { version: people[1].version });
      expect(dialog.getByRole('button', { name: 'Close contact' })).toBeDisabled();
      expect(dialog.getByRole('button', { name: 'Save' })).toBeDisabled();
      fireEvent(screen.getByRole('dialog'), new Event('cancel', { cancelable: true }));
      expect(screen.getByRole('dialog')).toBeInTheDocument();
      await act(async () => { pending.resolve(); });
      await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
      await screen.findAllByText('No contacts in this group.');
      expect(screen.getByRole('button', { name: 'Add a contact' })).toHaveFocus();
    } finally { pending.resolve(); confirm.mockRestore(); }
  });
  test('administrator cannot delete their own contact even when it appears in either group', async () => {
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(true);
    const api = directoryApi();
    try {
      workspace(<AdministrationPage />, api, 'Administrator', { personId: people[0].id });
      await openDirectoryContact('Contact 0', 'Management', 'Edit');
      expect(screen.getByRole('button', { name: 'Delete contact' })).toBeDisabled();
      expect(screen.getByText('You cannot delete your own administrator contact.')).toBeVisible();
      fireEvent.click(screen.getByRole('button', { name: 'Delete contact' }));
      expect(confirm).not.toHaveBeenCalled();
      expect(api.mock.calls.some(([, method]) => method === 'DELETE')).toBe(false);
    } finally { confirm.mockRestore(); }
  });
  test('delete failure preserves the edit draft and refresh supplies the current deletion version', async () => {
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(true);
    const original = directoryApi();
    let reads = 0;
    const api = vi.fn().mockImplementation((path: string, method?: string) => {
      if (method === 'DELETE') return Promise.reject(new ApiError(409, 'Contact changed. Refresh before deleting.'));
      if (path === '/people/contact-1' && reads++ > 0) return Promise.resolve({ ...people[1], version: 'AAAAAAAAAAI=' });
      return original(path);
    });
    try {
      workspace(<AdministrationPage />, api, 'Administrator');
      await openDirectoryContact('Contact 1', 'Residents', 'Edit');
      fireEvent.change(screen.getByLabelText('Email'), { target: { value: 'draft@example.invalid' } });
      fireEvent.click(screen.getByRole('button', { name: 'Delete contact' }));
      expect(await screen.findByRole('alert')).toHaveTextContent('Contact changed.');
      expect(screen.getByLabelText('Email')).toHaveValue('draft@example.invalid');
      expect(screen.getByRole('button', { name: 'Close contact' })).toBeEnabled();
      fireEvent.click(screen.getByRole('button', { name: 'Refresh contact' }));
      await waitFor(() => expect(screen.getByLabelText('Email')).toHaveValue(people[1].email));
      fireEvent.click(screen.getByRole('button', { name: 'Delete contact' }));
      await waitFor(() => expect(api).toHaveBeenCalledWith('/people/contact-1', 'DELETE', { version: 'AAAAAAAAAAI=' }));
    } finally { confirm.mockRestore(); }
  });
  test('a pending contact save blocks deletion and dismissal', async () => {
    const pending = Promise.withResolvers<(typeof people)[number]>();
    const original = directoryApi();
    const api = vi.fn().mockImplementation((path: string, method?: string) => method === 'PUT' ? pending.promise : original(path));
    try {
      workspace(<AdministrationPage />, api, 'Administrator');
      await openDirectoryContact('Contact 1', 'Residents', 'Edit');
      fireEvent.submit(screen.getByRole('form', { name: 'Update contact details for Contact 1' }));
      await waitFor(() => expect(screen.getByRole('button', { name: 'Delete contact' })).toBeDisabled());
      expect(screen.getByRole('button', { name: 'Close contact' })).toBeDisabled();
      fireEvent.click(screen.getByRole('button', { name: 'Delete contact' }));
      expect(api.mock.calls.some(([, method]) => method === 'DELETE')).toBe(false);
    } finally { await act(async () => { pending.resolve(people[1]); }); }
  });
});

  test('repair selector uses authorized units rather than every unit in the map', async () => {
    const api = vi.fn().mockImplementation(async (path: string) => path.startsWith('/buildings/building/maintenance-units')
      ? { items: [{ id: 'own', number: '101' }, { id: 'lobby', number: 'Lobby', isCommonSpace: true }], total: 2 }
      : path === '/maintenance-categories' ? [] : { items: [], total: 0 });
    workspace(<MaintenancePage />, api, 'Resident');
    const selector = await screen.findByLabelText('Unit or shared space');
    await waitFor(() => expect(within(selector).getAllByRole('option')).toHaveLength(3));
    expect(within(selector).getByRole('option', { name: 'Lobby (shared)' })).toBeInTheDocument();
    expect(api.mock.calls.some(([path]) => path.endsWith('/map'))).toBe(false);
    fireEvent.change(selector, { target: { value: 'lobby' } });
    fireEvent.change(screen.getByLabelText('Short title'), { target: { value: 'Lobby light' } });
    fireEvent.change(screen.getByLabelText('What needs repair?'), { target: { value: 'Light is out' } });
    fireEvent.submit(screen.getByRole('form', { name: 'Report a repair' }));
    await waitFor(() => expect(api).toHaveBeenCalledWith('/work-orders', 'POST', {
      unitId: 'lobby', title: 'Lobby light', description: 'Light is out', reportedBy: null, categoryId: null,
    }));
  });
  test('administrator can create a development login with a password field', async () => {
    const person = { id: 'newperson', displayName: 'New person', email: 'new@example.invalid', phone: '+12025550100', account: null };
    const api = vi.fn().mockImplementation(async (path: string) => path === '/people/newperson' ? person
      : path.includes('group=management') ? { items: [], total: 0, pageSize: 5 }
      : path.startsWith('/people') ? { items: [person], total: 1, pageSize: 5 } : {});
    workspace(<AdministrationPage />, api, 'Administrator', { localAccountsEnabled: true });
    expect(screen.queryByRole('form', { name: 'Create local login' })).not.toBeInTheDocument();
    await openDirectoryContact('New person');
    fireEvent.click(await screen.findByRole('button', { name: 'Create local login' }));
    const form = await screen.findByRole('form', { name: 'Create local login' });
    expect(within(form).queryByLabelText('Person for local login')).not.toBeInTheDocument();
    fireEvent.change(within(form).getByLabelText('New username'), { target: { value: 'newuser' } });
    const secret = within(form).getByLabelText('New password');
    expect(secret).toHaveAttribute('type', 'password');
    fireEvent.change(secret, { target: { value: 'password' } });
    fireEvent.submit(form);
    await waitFor(() => expect(api).toHaveBeenCalledWith('/accounts/local', 'POST', {
      personId: 'newperson', userName: 'newuser', password: 'password',
    }));
  });
  test('manager can edit and cancel a lease using its current version', async () => {
    const lease = { id: 'lease', householdId: 'household', householdName: 'Household', unitId: 'unit',
      from: '2026-01-01', until: '2027-01-01', monthlyRent: 731.0049, version: 'lease-version', cancelled: false };
    const api = vi.fn().mockImplementation(async (path: string) => path.endsWith('/map')
      ? { floors: [], units: [{ id: 'unit', number: '101' }], occupiedUnitIds: [], openWorkOrderUnitIds: [],
        unitStatuses: [{ unitId: 'unit', occupancy: 'Vacant', operationalState: 'Normal' }] }
      : path.includes('/units/unit/leases?') ? { items: [lease], total: 1 } : { items: [], total: 0 });
    workspace(<PropertiesPage />, api, 'BuildingManager');
    await screen.findAllByRole('option', { name: '101' });
    fireEvent.change(screen.getByLabelText('View history for unit'), { target: { value: 'unit' } });
    fireEvent.click(await screen.findByText('Change lease'));
    const form = await screen.findByRole('form', { name: 'Edit lease for Household' });
    fireEvent.change(within(form).getByLabelText('Updated lease end (exclusive)'), { target: { value: '2026-12-15' } });
    fireEvent.click(within(form).getByLabelText('Cancel lease'));
    expect(form).toBeValid();
    fireEvent.submit(form);
    await waitFor(() => expect(api).toHaveBeenCalledWith('/leases/lease', 'PUT', {
      from: '2026-01-01', until: '2026-12-15', monthlyRent: 731.0049, cancelled: true, version: 'lease-version',
    }));
  });
  test('manager can edit and withdraw an announcement with a confirmed versioned request', async () => {
    const notice = { id: 'notice', buildingId: 'building', floorId: null, targetRole: 'Resident',
      title: 'Water notice', body: 'Original', publishAt: '2026-12-01T10:00:00Z', expiresAt: '2099-12-01T10:00:00Z',
      version: 'notice-version', published: true, expired: false };
    const api = vi.fn().mockImplementation(async (path: string) => path.endsWith('/map') ? { units: [], floors: [] }
      : path.startsWith('/announcements?') ? { items: [notice], total: 1 } : {});
    const view = workspace(<AnnouncementsPage />, api, 'BuildingManager');
    fireEvent.click(await screen.findByText('Edit or withdraw announcement'));
    const form = await screen.findByRole('form', { name: 'Edit announcement Water notice' });
    fireEvent.change(within(form).getByLabelText('Updated announcement message'), { target: { value: 'Updated message' } });
    fireEvent.submit(form);
    await waitFor(() => expect(api).toHaveBeenCalledWith('/announcements/notice', 'PUT', expect.objectContaining({
      body: 'Updated message', targetRole: 'Resident', publishAt: notice.publishAt, version: 'notice-version',
    })));
    view.unmount();
    workspace(<AnnouncementsPage />, api, 'BuildingManager');
    fireEvent.click(await screen.findByText('Edit or withdraw announcement'));
    const removal = await screen.findByRole('form', { name: 'Withdraw announcement Water notice' });
    fireEvent.click(within(removal).getByLabelText('Confirm: Withdraw announcement Water notice'));
    fireEvent.submit(removal);
    await waitFor(() => expect(api).toHaveBeenCalledWith('/announcements/notice', 'DELETE', { version: 'notice-version' }));
  });
  test('editing an unpublished announcement preserves its floor when the options lookup fails', async () => {
    const notice = { id: 'notice', buildingId: 'building', floorId: 'floor', targetRole: null,
      title: 'Water notice', body: 'Original', publishAt: '2026-12-01T10:00:00Z', expiresAt: '2099-12-01T10:00:00Z',
      version: 'notice-version', published: false, expired: false };
    const api = vi.fn(async (path: string) => {
      if (path.endsWith('/map')) throw new ApiError(503, 'Floor options unavailable.');
      return path.startsWith('/announcements?') ? { items: [notice], total: 1 } : {};
    });
    workspace(<AnnouncementsPage />, api, 'BuildingManager');
    fireEvent.click(await screen.findByText('Edit or withdraw announcement'));
    const form = await screen.findByRole('form', { name: 'Edit announcement Water notice' });
    expect(await within(form).findByRole('alert')).toHaveTextContent('Floor options unavailable.');
    expect(within(form).getByLabelText('Updated floor audience')).toHaveValue('floor');
    fireEvent.submit(form);
    await waitFor(() => expect(api).toHaveBeenCalledWith('/announcements/notice', 'PUT', expect.objectContaining({
      floorId: 'floor',
    })));
  });

  test('manager records explicit meter installation and measurement details', async () => {
    const api = vi.fn(async (path: string) => path.endsWith('/map') ? { units: [], floors: [] }
      : path.startsWith('/billing/filter-options') ? { units: [], meterUtilities: [], tariffUtilities: [] }
      : path === '/settings/catalog' ? [{ id: 'utility', kind: 'UtilityType', name: 'cold-water', enabled: true }]
        : { items: [], total: 0 });
    workspace(<BillingPage />, api, 'BuildingManager');
    fireEvent.click(screen.getByRole('button', { name: 'Add meter' }));
    const form = await screen.findByRole('form', { name: 'Add meter' });
    await within(form).findByRole('option', { name: 'cold-water' });
    fireEvent.change(within(form).getByLabelText('Serial number'), { target: { value: 'CW-101' } });
    fireEvent.change(within(form).getByLabelText('Utility'), { target: { value: 'cold-water' } });
    fireEvent.change(within(form).getByLabelText('Unit of measure'), { target: { value: 'm3' } });
    fireEvent.change(within(form).getByLabelText('Installed on'), { target: { value: '2026-01-01' } });
    fireEvent.submit(form);
    await waitFor(() => expect(api).toHaveBeenCalledWith('/meters', 'POST', {
      buildingId: 'building', unitId: null, serialNumber: 'CW-101', utility: 'cold-water',
      unitOfMeasure: 'm3', installedOn: '2026-01-01',
    }));
  });

  test('manager can save meter retirement without deleting readings', async () => {
    const meter = { id: 'meter', serialNumber: 'Meter A', utility: 'water', unitId: null, version: 'meter-version',
      unitOfMeasure: 'm3', installedOn: '2026-01-01' };
    const api = vi.fn().mockImplementation(async (path: string) => path.endsWith('/map') ? { units: [], floors: [] }
      : path.startsWith('/billing/filter-options') ? { units: [], meterUtilities: [], tariffUtilities: [] }
      : path === '/settings/catalog' ? [{ id: 'utility', kind: 'UtilityType', name: 'water', enabled: true }]
        : path.startsWith('/meters?') ? { items: [meter], total: 1 } : { items: [], total: 0 });
    workspace(<BillingPage />, api, 'BuildingManager');
    fireEvent.click(await screen.findByRole('button', { name: 'Manage meter Meter A' }));
    const form = screen.getByRole('form', { name: 'Edit meter Meter A' });
    fireEvent.change(within(form).getByLabelText('Retirement date (optional)'), { target: { value: '2026-11-30' } });
    fireEvent.submit(form);
    await waitFor(() => expect(api).toHaveBeenCalledWith('/meters/meter', 'PUT', {
      serialNumber: 'Meter A', utility: 'water', unitId: null, retiredOn: '2026-11-30', version: 'meter-version',
      unitOfMeasure: 'm3', installedOn: '2026-01-01',
    }));
  });
test('administrator is not an implicit manager, resident, or technician', () => {
  const admin = profile('Administrator');
  expect(permits(admin, 'Administrator')).toBe(true);
  for (const role of ['BuildingManager', 'Resident', 'Technician'] as Role[])
    expect(permits(admin, role, 'building')).toBe(false);
  expect(readsBuilding(admin, 'any-building')).toBe(true);
  expect(permits(profile('BuildingManager'), 'BuildingManager', 'other')).toBe(false);
});
test('page permissions exclude technician billing and resident audit even for direct routes', () => {
  expect(canVisit(profile('Technician'), 'billing', 'building')).toBe(false);
  expect(canVisit(profile('Technician'), 'residents', 'building')).toBe(false);
  expect(canVisit(profile('Resident'), 'audit', 'building')).toBe(false);
  expect(canVisit(profile('BuildingManager'), 'settings', 'building')).toBe(true);
  expect(canVisit(profile('BuildingManager'), 'administration', 'building')).toBe(false);
  expect(canVisit(profile('Administrator'), 'audit', '')).toBe(true);
});
test.each(['Resident', 'Technician'] as Role[])('%s cannot visit property management but retains the scoped map', role => {
  expect(canVisit(profile(role), 'properties', 'building')).toBe(false);
  expect(canVisit(profile(role), 'map', 'building')).toBe(true);
  expect(canVisit(profile(role), 'map', 'other')).toBe(false);
});
test('property management respects additive building-scoped roles', () => {
  expect(canVisit(profile('Administrator'), 'properties', 'other')).toBe(true);
  expect(canVisit(profile('BuildingManager'), 'properties', 'building')).toBe(true);
  expect(canVisit(profile('BuildingManager'), 'properties', 'other')).toBe(false);
  const mixed = { ...profile('Resident'), roles: [
    ...profile('Resident').roles, { id: 'manager-grant', role: 'BuildingManager' as Role, buildingId: 'other' },
  ] };
  expect(canVisit(mixed, 'properties', 'building')).toBe(false);
  expect(canVisit(mixed, 'properties', 'other')).toBe(true);
});
test('resident property component is blocked without fetching the management data', () => {
  const api = vi.fn();
  workspace(<PropertiesPage />, api, 'Resident');
  expect(screen.getByRole('alert')).toHaveTextContent('does not have access to property management');
  expect(api).not.toHaveBeenCalled();
});

test('Properties announces inventory loading before rendering the scoped floor map and table', async () => {
  const pending = Promise.withResolvers<BuildingMap>();
  workspace(<PropertiesPage />, vi.fn(async (path: string) => path.endsWith('/map') ? pending.promise :
    path.startsWith('/buildings/building/units?') ? pending.promise.then(map => ({ items: map.units, total: map.units.length, pageSize: 25 })) :
      { items: [], total: 0, pageSize: 25 }), 'BuildingManager');

  const inventory = within(screen.getByRole('region', { name: 'Property inventory' }));
  expect(inventory.getByText('Loading property inventory...')).toBeVisible();
  expect(inventory.getByText('Loading unit inventory...')).toBeVisible();
  expect(inventory.queryByRole('table')).not.toBeInTheDocument();
  expect(inventory.queryByText('No floors configured.')).not.toBeInTheDocument();

  pending.resolve({
    floors: [{ id: 'floor', name: 'First floor', number: 1, version: 'v1' }],
    units: [{ id: 'unit', buildingId: 'building', floorId: 'floor', number: '101', area: 70,
      x: 0, y: 0, width: 90, height: 90, isCommonSpace: false, version: 'v1' }],
    occupiedUnitIds: [], openWorkOrderUnitIds: [], unitStatuses: [],
  });
  expect(await inventory.findByRole('img', { name: 'First floor unit layout' })).toBeVisible();
  expect(inventory.getByRole('cell', { name: '101' })).toBeVisible();
  expect(inventory.queryByText('Loading property inventory...')).not.toBeInTheDocument();
  expect(inventory.queryByText('Loading unit inventory...')).not.toBeInTheDocument();
});

test('Properties distinguishes an inventory error from an empty result after retry', async () => {
  const retry = Promise.withResolvers<BuildingMap>();
  let retrying = false;
  const api = vi.fn(async (path: string) => {
    if (!path.endsWith('/map')) return { items: [], total: 0, pageSize: 25 };
    if (retrying) return retry.promise;
    throw new ApiError(503, 'Inventory unavailable.', 'fixture-ref');
  });
  workspace(<PropertiesPage />, api, 'BuildingManager');

  const inventory = within(screen.getByRole('region', { name: 'Property inventory' }));
  expect(await inventory.findByRole('alert')).toHaveTextContent('Inventory unavailable.');
  expect(inventory.queryByText('No floors configured.')).not.toBeInTheDocument();

  retrying = true;
  fireEvent.click(inventory.getByRole('button', { name: 'Retry property inventory' }));
  expect(inventory.getByText('Loading property inventory...')).toBeVisible();
  retry.resolve({ floors: [], units: [], occupiedUnitIds: [], openWorkOrderUnitIds: [], unitStatuses: [] });

  expect(await inventory.findByText('No floors configured.')).toBeVisible();
  expect(inventory.queryByRole('alert')).not.toBeInTheDocument();
  expect(inventory.queryByRole('table')).not.toBeInTheDocument();
});

test('resident floor map is read-only and excludes the property inventory and lease controls', async () => {
  const api = vi.fn().mockResolvedValue({
    floors: [{ id: 'floor', number: 1, name: 'First floor' }],
    units: [{ id: 'unit', floorId: 'floor', number: '101', area: 70, x: 0, y: 0, width: 90, height: 90 }],
    occupiedUnitIds: null, openWorkOrderUnitIds: ['unit'],
    unitStatuses: [{ unitId: 'unit', occupancy: null, operationalState: 'OpenIssue' }],
  });
  workspace(<BuildingMapPage />, api, 'Resident');
  expect(await screen.findByRole('group', { name: 'First floor unit layout' })).toBeInTheDocument();
  expect(screen.getByText('101')).toBeInTheDocument();
  expect(screen.queryByRole('table')).not.toBeInTheDocument();
  expect(screen.queryByRole('form')).not.toBeInTheDocument();
  expect(screen.queryByLabelText('View leases for unit')).not.toBeInTheDocument();
});

test('the standalone floor map retries a failed scoped read without leaving the view', async () => {
  const retry = Promise.withResolvers<BuildingMap>();
  const api = vi.fn()
    .mockRejectedValueOnce(new ApiError(503, 'Floor map unavailable.'))
    .mockReturnValue(retry.promise);
  workspace(<BuildingMapPage />, api, 'Resident');
  expect(await screen.findByRole('alert')).toHaveTextContent('Floor map unavailable.');
  expect(screen.queryByText('No floors configured.')).not.toBeInTheDocument();

  fireEvent.click(screen.getByRole('button', { name: 'Retry loading floor map' }));
  expect(screen.getByRole('status')).toHaveTextContent('Loading floor map...');
  expect(api.mock.calls).toEqual([['/buildings/building/map'], ['/buildings/building/map']]);
  retry.resolve({ floors: [], units: [], occupiedUnitIds: null, openWorkOrderUnitIds: [], unitStatuses: [] });
  expect(await screen.findByText('No floors configured.')).toBeVisible();
  expect(screen.queryByRole('alert')).not.toBeInTheDocument();
});

test('resident forms distinguish a completed empty lookup from a pending one', async () => {
  const people = Promise.withResolvers<{ items: []; total: 0 }>();
  const residents = Promise.withResolvers<{ items: []; total: 0 }>();
  const api = vi.fn().mockImplementation(async (path: string) => {
    if (path === '/buildings/building/people?page=1&pageSize=100') return people.promise;
    if (path === '/buildings/building/residents?page=1&pageSize=100') return residents.promise;
    if (path === '/buildings/building/map') return { floors: [], units: [], occupiedUnitIds: [], openWorkOrderUnitIds: [] };
    return { items: [], total: 0 };
  });
  workspace(<ResidentsPage />, api, 'BuildingManager', { localAccountsEnabled: true });

  const person = within(screen.getByLabelText('Person to update'));
  const localResident = within(screen.getByLabelText('Resident for local login'));
  expect(person.getByRole('option', { name: 'Loading people...' })).toBeVisible();
  expect(localResident.getByRole('option', { name: 'Loading residents...' })).toBeVisible();

  residents.resolve({ items: [], total: 0 });
  expect(await localResident.findByRole('option', { name: 'No residents available' })).toBeVisible();
  expect(person.queryByRole('option', { name: 'No people available' })).not.toBeInTheDocument();
  fireEvent.click(screen.getByText('Invite resident access (advanced Microsoft sign-in setup)'));
  expect(within(screen.getByLabelText('Resident to invite')).getByRole('option', { name: 'No residents available' })).toBeVisible();

  people.resolve({ items: [], total: 0 });
  expect(await person.findByRole('option', { name: 'No people available' })).toBeVisible();
});

test.each([
  { resource: 'people', label: 'Person to update', loading: 'Loading people...', failed: 'People lookup failed. Retry loading choices.',
    empty: 'No people available', item: { id: 'person-choice', displayName: 'Synthetic person' }, populated: 'Synthetic person' },
  { resource: 'residents', label: 'Resident for local login', loading: 'Loading residents...', failed: 'Resident lookup failed. Retry loading choices.',
    empty: 'No residents available', item: { id: 'resident-choice', displayName: 'Synthetic resident' }, populated: 'Synthetic resident' },
  { resource: 'households', label: 'Household for member', loading: 'Loading households...', failed: 'Household lookup failed. Retry loading choices.',
    empty: 'No households available', item: { id: 'household-choice', name: 'Synthetic household' }, populated: 'Synthetic household' },
  { resource: 'leases', label: 'Lease', loading: 'Loading leases...', failed: 'Lease lookup failed. Retry loading choices.',
    empty: 'No leases available for occupancy', item: { id: 'lease-choice', unitNumber: '101', householdName: 'Synthetic household',
      from: '2026-01-01', until: '2027-01-01', cancelled: false }, populated: 'Unit 101 · Synthetic household · 2026-01-01 to 2027-01-01' },
])('$resource choices distinguish pending, failure, retry, empty and populated results independently', async ({
  resource, label, loading, failed, empty, item, populated,
}) => {
  const pending = Promise.withResolvers<{ items: typeof item[]; total: number }>();
  let outcome: 'pending' | 'empty' | 'populated' = 'pending';
  const api = vi.fn(async (path: string) => {
    if (path === `/buildings/building/${resource}?page=1&pageSize=100`) {
      if (outcome === 'pending') return pending.promise;
      return { items: outcome === 'empty' ? [] : [item], total: outcome === 'empty' ? 0 : 1 };
    }
    if (path.endsWith('/map')) return { floors: [], units: [], occupiedUnitIds: [], openWorkOrderUnitIds: [], unitStatuses: [] };
    return { items: [], total: 0 };
  });
  const view = workspace(<ResidentsPage />, api, 'BuildingManager', { localAccountsEnabled: true });
  let choices = within(screen.getByLabelText(label, { exact: true }));
  expect(choices.getByRole('option', { name: loading })).toBeVisible();
  expect(choices.queryByRole('option', { name: empty })).not.toBeInTheDocument();
  // Other lookups have completed without waiting for this dataset.
  const otherLabel = resource === 'households' ? 'Person to update' : 'Household for member';
  const otherEmpty = resource === 'households' ? 'No people available' : 'No households available';
  expect(await within(screen.getByLabelText(otherLabel)).findByRole('option', { name: otherEmpty })).toBeVisible();
  await act(async () => pending.reject(new ApiError(503, 'Choices temporarily unavailable.')));
  expect(await choices.findByRole('option', { name: failed })).toBeVisible();
  expect(choices.queryByRole('option', { name: empty })).not.toBeInTheDocument();

  outcome = 'empty';
  fireEvent.click(screen.getByRole('button', { name: 'Retry resident and lease choices' }));
  expect(await choices.findByRole('option', { name: empty })).toBeVisible();
  expect(screen.queryByRole('button', { name: 'Retry resident and lease choices' })).not.toBeInTheDocument();

  view.unmount();
  outcome = 'pending';
  workspace(<ResidentsPage />, api, 'BuildingManager', { localAccountsEnabled: true });
  choices = within(screen.getByLabelText(label, { exact: true }));
  expect(await choices.findByRole('option', { name: failed })).toBeVisible();
  outcome = 'populated';
  fireEvent.click(screen.getByRole('button', { name: 'Retry resident and lease choices' }));
  expect(await choices.findByRole('option', { name: populated })).toBeVisible();
  expect(choices.queryByRole('option', { name: empty })).not.toBeInTheDocument();
});

test('floor-edit choices report pending, failed, empty and populated maps with recovery', async () => {
  const pending = Promise.withResolvers<BuildingMap>();
  let outcome: 'pending' | 'empty' | 'populated' = 'pending';
  const api = vi.fn(async (path: string) => {
    if (!path.endsWith('/map')) return { items: [], total: 0, pageSize: 25 };
    if (outcome === 'pending') return pending.promise;
    return { floors: outcome === 'empty' ? [] : [{ id: 'floor', name: 'Synthetic floor', number: 1, version: 'version' }],
      units: [], occupiedUnitIds: [], openWorkOrderUnitIds: [], unitStatuses: [] };
  });
  const view = workspace(<PropertiesPage />, api, 'BuildingManager');
  let layout = within(screen.getByRole('region', { name: 'Floor and unit layout choices' }));
  const creation = within(screen.getByRole('form', { name: 'Add unit or shared space' }));
  expect(layout.getByRole('status')).toHaveTextContent('Loading floor and unit layout choices...');
  expect(layout.getByRole('option', { name: 'Loading floors...' })).toBeVisible();
  expect(creation.getByRole('option', { name: 'Loading floors...' })).toBeVisible();
  await act(async () => pending.reject(new ApiError(503, 'Map temporarily unavailable.')));
  expect(await layout.findByRole('alert')).toHaveTextContent('Map temporarily unavailable.');
  expect(layout.getByRole('option', { name: 'Floor lookup failed. Retry loading choices.' })).toBeVisible();
  expect(creation.getByRole('option', { name: 'Floor lookup failed. Retry loading choices.' })).toBeVisible();
  expect(layout.queryByRole('option', { name: 'No floors available' })).not.toBeInTheDocument();
  outcome = 'empty';
  fireEvent.click(layout.getByRole('button', { name: 'Retry floor and unit layout choices' }));
  expect(await layout.findByRole('option', { name: 'No floors available' })).toBeVisible();
  expect(creation.getByRole('option', { name: 'No floors available' })).toBeVisible();

  view.unmount();
  outcome = 'pending';
  workspace(<PropertiesPage />, api, 'BuildingManager');
  layout = within(screen.getByRole('region', { name: 'Floor and unit layout choices' }));
  await layout.findByRole('button', { name: 'Retry floor and unit layout choices' });
  outcome = 'populated';
  fireEvent.click(layout.getByRole('button', { name: 'Retry floor and unit layout choices' }));
  expect(await layout.findByRole('option', { name: 'Synthetic floor' })).toBeVisible();
  expect(layout.queryByRole('option', { name: 'No floors available' })).not.toBeInTheDocument();
});

test('work-order actions distinguish triage, assigned execution, hold, and resident confirmation', () => {
  expect(availableTransitions({ ...work, status: 'Assigned' }, true, false, false)).toEqual(['Cancelled']);
  expect(availableTransitions({ ...work, status: 'InProgress' }, true, false, false)).toEqual([]);
  expect(availableTransitions({ ...work, status: 'InProgress' }, false, true, false)).toEqual(['OnHold', 'Resolved']);
  expect(availableTransitions({ ...work, status: 'OnHold' }, false, true, false)).toEqual(['InProgress']);
  expect(availableTransitions(work, false, true, false)).toEqual([]);
  expect(availableTransitions(work, false, false, true)).toEqual(['Closed', 'InProgress']);
  expect(availableTransitions(work, false, false, true, false)).toEqual(['Closed']);
  expect(availableTransitions({ ...work, status: 'Triaged', technicianId: null }, true, false, false)).toEqual(['Cancelled']);
});
test('administrator sees private notes read-only and no comment, payment, or execution forms', async () => {
  const api = vi.fn().mockImplementation(async (path: string) => path === '/work-orders/repair'
    ? { workOrder: work, history: [], comments: [], attachments: [] }
    : path.includes('internal-notes') ? { items: [{ id: 'note', text: 'Private synthetic note', at: '2026-12-01' }], total: 1 }
      : path.includes('technicians') ? { items: [], total: 0 } : { floors: [], units: [] });
  workspace(<WorkOrderPage id="repair" />, api, 'Administrator');
  expect(await screen.findByText('Private synthetic note')).toBeInTheDocument();
  expect(screen.queryByRole('form', { name: 'Add private staff note' })).not.toBeInTheDocument();
  expect(screen.queryByRole('form', { name: 'Add public comment' })).not.toBeInTheDocument();
  expect(screen.queryByRole('button', { name: 'Confirm and close' })).not.toBeInTheDocument();
  expect(screen.queryByRole('button', { name: 'Reopen repair' })).not.toBeInTheDocument();
  expect(screen.queryByRole('form', { name: 'Attach a repair image' })).not.toBeInTheDocument();
});
test('saving an assignment displays its technician and Assigned status without a second handoff', async () => {
  let current = { ...work, status: 'Triaged' as WorkStatus, technicianId: null as string | null };
  const api = vi.fn().mockImplementation(async (path: string, method?: string, body?: { technicianId: string }) => {
    if (path.endsWith('/assignment') && method === 'PUT') {
      current = { ...current, technicianId: body!.technicianId, status: 'Assigned', version: 'assigned-version' };
      return current;
    }
    if (path === '/work-orders/repair') return {
      workOrder: current, assignedTechnician: current.technicianId
        ? { id: current.technicianId, displayName: 'Synthetic technician' } : null,
      history: [], comments: [], attachments: [],
    };
    if (path.includes('/technicians')) return { items: [{ id: 'Technician', displayName: 'Synthetic technician' }], total: 1 };
    if (path.endsWith('/map')) return { units: [], floors: [] };
    return { items: [], total: 0 };
  });
  workspace(<WorkOrderPage id="repair" />, api, 'BuildingManager');
  expect(await screen.findByText('Unassigned')).toBeInTheDocument();
  const selector = await screen.findByLabelText('Building technician');
  await within(selector).findByRole('option', { name: 'Synthetic technician' });
  fireEvent.change(selector, { target: { value: 'Technician' } });
  fireEvent.submit(screen.getByRole('form', { name: 'Assign technician' }));
  await waitFor(() => expect(api).toHaveBeenCalledWith('/work-orders/repair/assignment', 'PUT',
    { technicianId: 'Technician', version: work.version }));
  expect(await screen.findByText('Status: Assigned')).toBeInTheDocument();
  expect(screen.getByText('Synthetic technician', { selector: 'p' })).toBeInTheDocument();
  expect(screen.queryByRole('button', { name: 'Mark assigned' })).not.toBeInTheDocument();
  expect(api.mock.calls.some(([, method]) => method === 'POST')).toBe(false);
  expect(screen.queryByRole('button', { name: 'Start work' })).not.toBeInTheDocument();
});
test('an assigned technician can start, hold, resume and resolve while viewing attributed notes', async () => {
  let current = { ...work, status: 'Assigned' as WorkStatus };
  const api = vi.fn().mockImplementation(async (path: string, method?: string, body?: { status: WorkStatus }) => {
    if (path.endsWith('/transitions') && method === 'POST') {
      current = { ...current, status: body!.status, version: `${current.version}-next` };
      return current;
    }
    if (path === '/work-orders/repair') return {
      workOrder: current, assignedTechnician: { id: 'Technician', displayName: 'Synthetic technician' },
      history: [], comments: [{ id: 'comment', text: 'Public progress', authorName: 'Synthetic technician', at: work.dueAt }],
      attachments: [],
    };
    if (path.includes('/internal-notes')) return { items: [
      { id: 'note', text: 'Private findings', authorName: 'Synthetic technician', at: work.dueAt },
    ], total: 1 };
    return { units: [], floors: [] };
  });
  workspace(<WorkOrderPage id="repair" />, api, 'Technician');
  expect(await screen.findByText('Private findings')).toBeInTheDocument();
  expect(screen.getAllByText(/Synthetic technician/).length).toBeGreaterThanOrEqual(3);
  for (const [action, status] of [
    ['Start work', 'InProgress'], ['Put on hold', 'OnHold'], ['Resume work', 'InProgress'], ['Resolve repair', 'Resolved'],
  ] as const) {
    const version = current.version;
    fireEvent.click(await screen.findByRole('button', { name: action }));
    await waitFor(() => expect(api).toHaveBeenCalledWith('/work-orders/repair/transitions', 'POST', { status, version }));
    await waitFor(() => expect(screen.getByText(`Status: ${status === 'InProgress' ? 'In progress' : status === 'OnHold' ? 'On hold' : status}`)).toBeInTheDocument());
  }
  expect(screen.queryByRole('button', { name: 'Confirm and close' })).not.toBeInTheDocument();
  expect(screen.queryByRole('form', { name: 'Assign technician' })).not.toBeInTheDocument();
  expect(api.mock.calls.some(([path]) => path.includes('/technicians'))).toBe(false);
});
test('administrator cannot simulate payment through the UI', async () => {
  const api = vi.fn().mockResolvedValue({ statement: { id: 'statement', total: 100 }, paid: 0, lines: [],
    adjustments: [], payments: [], adjustedTotal: 100, balance: 100, dueDate: '2026-12-31' });
  workspace(<StatementView id="statement" />, api, 'Administrator');
  expect(await screen.findByText('Statement details')).toBeInTheDocument();
  expect(screen.queryByRole('form', { name: 'Record simulated payment' })).not.toBeInTheDocument();
  expect(screen.queryByRole('form', { name: 'Add statement adjustment' })).not.toBeInTheDocument();
});
test('manager configuration is read-only while administrator can manage catalogs', async () => {
  const api = vi.fn().mockImplementation(async (path: string) => path.endsWith('sla')
    ? [{ priority: 'Normal', hours: 72, autoCloseHours: 72 }]
    : [{ id: 'water', kind: 'UtilityType', name: 'water', enabled: true }]);
  workspace(<SettingsPage />, api, 'BuildingManager');
  expect(await screen.findByText(/Normal: 72 hours/)).toBeInTheDocument();
  expect(screen.queryByRole('form')).not.toBeInTheDocument();
  expect(screen.queryByRole('button', { name: 'Disable water' })).not.toBeInTheDocument();
});

test.each([
  {
    path: '/settings/sla', otherPath: '/settings/catalog',
    section: 'SLA policies (read only)', otherSection: 'Categories and utility types',
    loading: 'Loading SLA policies...', otherLoading: 'Loading categories and utility types...',
    retry: 'Retry SLA policies', empty: 'No SLA policies configured.',
    otherData: [{ id: 'water', kind: 'UtilityType', name: 'water', enabled: true }],
    otherText: 'UtilityType: water (Enabled)',
  },
  {
    path: '/settings/catalog', otherPath: '/settings/sla',
    section: 'Categories and utility types', otherSection: 'SLA policies (read only)',
    loading: 'Loading categories and utility types...', otherLoading: 'Loading SLA policies...',
    retry: 'Retry categories and utility types', empty: 'No categories or utility types configured.',
    otherData: [{ priority: 'Normal', hours: 72, autoCloseHours: 72 }],
    otherText: 'Normal: 72 hours; auto-close after 72 hours.',
  },
])('$section can retry independently without hiding the other Settings list', async ({
  path, otherPath, section, otherSection, loading, otherLoading, retry, empty, otherData, otherText,
}) => {
  const first = Promise.withResolvers<never>();
  const second = Promise.withResolvers<never[]>();
  const other = Promise.withResolvers<typeof otherData>();
  const load = vi.fn().mockReturnValueOnce(first.promise).mockReturnValueOnce(second.promise);
  const api = vi.fn((url: string) => url === path ? load() : other.promise);
  workspace(<SettingsPage />, api, 'BuildingManager');

  const list = within(screen.getByRole('region', { name: section }));
  const sibling = within(screen.getByRole('region', { name: otherSection }));
  expect(list.getByRole('status')).toHaveTextContent(loading);
  expect(sibling.getByRole('status')).toHaveTextContent(otherLoading);
  expect(list.queryByText(empty)).not.toBeInTheDocument();

  other.resolve(otherData);
  expect(await sibling.findByText(otherText)).toBeVisible();
  first.reject(new Error('Settings request failed.'));
  expect(await list.findByRole('alert')).toHaveTextContent('Settings request failed.');
  expect(sibling.queryByRole('alert')).not.toBeInTheDocument();
  expect(list.queryByText(empty)).not.toBeInTheDocument();

  fireEvent.click(list.getByRole('button', { name: retry }));
  expect(list.getByRole('status')).toHaveTextContent(loading);
  expect(sibling.getByText(otherText)).toBeVisible();
  second.resolve([]);

  expect(await list.findByText(empty)).toBeVisible();
  expect(list.queryByRole('alert')).not.toBeInTheDocument();
  expect(sibling.getByText(otherText)).toBeVisible();
  expect(api.mock.calls.filter(([url]) => url === path)).toHaveLength(2);
  expect(api.mock.calls.filter(([url]) => url === otherPath)).toHaveLength(1);
});

test('resident directory renders without manager mutation forms', async () => {
  const api = vi.fn().mockImplementation(async (path: string) => path.endsWith('/map') ? { units: [], floors: [] }
    : { items: [{ id: 'person', displayName: 'Own person' }], total: 1 });
  workspace(<ResidentsPage />, api, 'Resident');
  expect((await screen.findAllByText('Own person')).length).toBeGreaterThan(0);
  expect(screen.queryByRole('form')).not.toBeInTheDocument();
  expect(screen.getByLabelText('View history for unit')).toBeInTheDocument();
  expect(screen.queryByRole('region', { name: 'Existing leases' })).not.toBeInTheDocument();
  expect(screen.queryByRole('region', { name: 'Lease drafts' })).not.toBeInTheDocument();
  expect(api.mock.calls.some(([path]) => path.startsWith('/buildings/building/leases'))).toBe(false);
  expect(api.mock.calls.some(([path]) => path.startsWith('/buildings/building/lease-drafts'))).toBe(false);
});
test('manager saves a lease draft and can retry after an activation conflict', async () => {
  const root = '/buildings/building/lease-drafts';
  const draft = { id: 'draft', unitId: 'unit', unitNumber: '101', householdId: 'household',
    householdName: 'Synthetic household', from: '2035-01-01', until: '2035-02-01', monthlyRent: 825 };
  let saved = false;
  let attempts = 0;
  const api = vi.fn().mockImplementation(async (path: string, method?: string) => {
    if (path === root && method === 'POST') {
      saved = true;
      return draft;
    }
    if (path === `${root}/draft/activate` && method === 'POST') {
      if (++attempts === 1) throw new ApiError(409, 'The requested lease overlaps an existing lease.');
      saved = false;
      return draft;
    }
    if (path.startsWith(`${root}?`)) return { items: saved ? [draft] : [], total: saved ? 1 : 0 };
    if (path.startsWith('/buildings/building/households?')) return {
      items: [{ id: 'household', name: 'Synthetic household' }], total: 1,
    };
    if (path.endsWith('/map')) return { floors: [], units: [{ id: 'unit', number: '101', isCommonSpace: false }] };
    return { items: [], total: 0 };
  });
  workspace(<ResidentsPage />, api, 'BuildingManager');
  const form = screen.getByRole('form', { name: 'Draft a lease for an existing household' });
  await within(form).findByRole('option', { name: '101' });
  await within(form).findByRole('option', { name: 'Synthetic household' });
  fireEvent.change(within(form).getByLabelText('Residential unit'), { target: { value: 'unit' } });
  fireEvent.change(within(form).getByLabelText('Household to lease to'), { target: { value: 'household' } });
  fireEvent.change(within(form).getByLabelText('Lease start'), { target: { value: draft.from } });
  fireEvent.change(within(form).getByLabelText('Lease end (exclusive)'), { target: { value: draft.until } });
  fireEvent.change(within(form).getByLabelText('Monthly rent'), { target: { value: '825' } });
  fireEvent.change(within(form).getByLabelText('Currency code'), { target: { value: 'EUR' } });
  fireEvent.change(within(form).getByLabelText('Agreed deposit (optional)'), { target: { value: '0' } });
  fireEvent.change(within(form).getByLabelText('Manager notes (optional)'), { target: { value: 'Synthetic note' } });
  fireEvent.submit(form);
  const section = screen.getByRole('region', { name: 'Lease drafts' });
  fireEvent.click(await within(section).findByText('Review draft for unit 101'));
  expect(api).toHaveBeenCalledWith(root, 'POST', {
    unitId: draft.unitId, householdId: draft.householdId, from: draft.from, until: draft.until, monthlyRent: draft.monthlyRent,
    terms: { currency: 'EUR', deposit: 0, notes: 'Synthetic note' },
  });
  const activate = within(section).getByRole('button', { name: 'Activate lease' });
  fireEvent.click(activate);
  expect(await within(section).findByText('The requested lease overlaps an existing lease.')).toBeVisible();
  expect(within(section).getByText('Review draft for unit 101')).toBeInTheDocument();
  fireEvent.click(activate);
  await waitFor(() => expect(within(section).queryByText('Review draft for unit 101')).not.toBeInTheDocument());
  expect(within(section).getByText('Lease activated for unit 101.')).toBeVisible();
  expect(api).toHaveBeenCalledWith(`${root}/draft/activate`, 'POST');
});

test('lease actions retain pending input across reloads and focus the result outside the rows', async () => {
  const lease = { id: 'lease', householdId: 'household', householdName: 'Household', unitId: 'unit', unitNumber: '101',
    from: '2000-01-01', until: '2099-01-01', monthlyRent: 731.0049, currency: 'EUR', version: 'lease-version', cancelled: false, residentNames: [] };
  const pending = Promise.withResolvers<never>();
  const refreshed = Promise.withResolvers<{ items: typeof lease[]; total: number; pageSize: number }>();
  const historyPath = '/buildings/building/leases';
  let holdReload = false;
  const api = vi.fn(async (path: string, method?: string) => {
    if (path === '/leases/lease/terminate') return pending.promise;
    if (path === `${historyPath}/lease/renewal-drafts` && method === 'POST') {
      holdReload = true;
      return { id: 'draft' };
    }
    if (path.startsWith(`${historyPath}?`))
      return holdReload ? refreshed.promise : { items: [lease], total: 1, pageSize: 25 };
    if (path.endsWith('/map')) return { units: [], floors: [] };
    return { items: [], total: 0 };
  });
  workspace(<ResidentsPage />, api, 'BuildingManager');
  const section = within(screen.getByRole('region', { name: 'Existing leases' }));
  fireEvent.click(await section.findByText('Terminate lease early'));
  fireEvent.click(section.getByText('Draft renewal for unit 101'));
  const termination = section.getByRole('form', { name: 'Terminate lease for Household' });
  const renewal = section.getByRole('form', { name: /Draft renewal for Household/ });
  const reason = within(termination).getByLabelText('Termination reason');
  fireEvent.change(within(termination).getByLabelText('Termination effective date'), { target: { value: '2098-01-01' } });
  fireEvent.change(reason, { target: { value: 'Synthetic agreement' } });
  fireEvent.submit(termination);
  fireEvent.click(within(renewal).getByLabelText('Continue memberships ending with this lease'));
  fireEvent.change(within(renewal).getByLabelText('Renewal end (exclusive)'), { target: { value: '2100-01-01' } });
  fireEvent.submit(renewal);
  expect(await section.findByText('Renewal draft saved for unit 101.')).toBeVisible();
  const feedback = section.getByRole('group', { name: 'Lease action result' });
  expect(feedback).toHaveFocus();
  expect(reason).toHaveValue('Synthetic agreement');
  expect(api).toHaveBeenCalledWith(`${historyPath}/lease/renewal-drafts`, 'POST', expect.objectContaining({ continueMemberships: true }));
  await act(async () => refreshed.resolve({ items: [], total: 0, pageSize: 25 }));
  expect(termination).not.toBeInTheDocument();
  await act(async () => pending.reject(new ApiError(409, 'The lease changed while you were editing.')));
  expect(await within(feedback).findByRole('alert')).toHaveTextContent('The lease changed while you were editing.');
  expect(feedback).toHaveFocus();
});

test.each([false, true])('lease forms keep dirty inputs only on an unchanged-version refresh (changed: %s)', async changed => {
  const lease = { id: 'lease', householdId: 'household', householdName: 'Household', unitId: 'unit', unitNumber: '101',
    from: '2000-01-01', until: '2099-01-01', monthlyRent: 731, currency: 'EUR', version: 'lease-v1', cancelled: false, residentNames: [] };
  const refreshed = Promise.withResolvers<{ items: typeof lease[]; total: number; pageSize: number }>();
  const historyPath = '/buildings/building/leases';
  let reloading = false;
  const api = vi.fn(async (path: string, method?: string) => {
    if (path === `${historyPath}/lease/renewal-drafts` && method === 'POST') {
      reloading = true;
      return { id: 'draft' };
    }
    if (path.startsWith(`${historyPath}?`))
      return reloading ? refreshed.promise : { items: [lease], total: 1, pageSize: 25 };
    if (path.endsWith('/map')) return { units: [], floors: [] };
    return { items: [], total: 0 };
  });
  workspace(<ResidentsPage />, api, 'BuildingManager');
  const section = within(screen.getByRole('region', { name: 'Existing leases' }));
  fireEvent.click(await section.findByText('Change lease'));
  fireEvent.click(section.getByText('Terminate lease early'));
  fireEvent.click(section.getByText('Draft renewal for unit 101'));
  const rent = () => section.getByLabelText('Updated monthly rent');
  const reason = () => section.getByLabelText('Termination reason');
  const oldRent = rent();
  const oldReason = reason();
  fireEvent.change(oldRent, { target: { value: '800' } });
  fireEvent.change(oldReason, { target: { value: 'Unsaved reason' } });
  const renewal = section.getByRole('form', { name: /Draft renewal for Household/ });
  fireEvent.change(within(renewal).getByLabelText('Renewal end (exclusive)'), { target: { value: '2100-01-01' } });
  fireEvent.submit(renewal);
  expect(await section.findByText('Renewal draft saved for unit 101.')).toBeVisible();
  expect(rent()).toBe(oldRent);
  expect(reason()).toBe(oldReason);
  const latest = changed ? { ...lease, monthlyRent: 900, version: 'lease-v2' } : lease;
  await act(async () => refreshed.resolve({ items: [latest], total: 1, pageSize: 25 }));
  expect(rent()).toHaveValue(changed ? 900 : 800);
  expect(reason()).toHaveValue(changed ? '' : 'Unsaved reason');
});

test('a delayed lease conflict stays visible after another activation reloads the list', async () => {
  const root = '/buildings/building/lease-drafts';
  const first = { id: 'first', unitId: 'unit', unitNumber: '101', householdId: 'household',
    householdName: 'Synthetic household', from: '2035-01-01', until: '2035-02-01', monthlyRent: 825.0049 };
  const second = { ...first, id: 'second', monthlyRent: 826.1235 };
  const winner = Promise.withResolvers<void>();
  const loser = Promise.withResolvers<void>();
  let items = [first, second];
  const api = vi.fn().mockImplementation(async (path: string) => {
    if (path === `${root}/first/activate`) {
      await winner.promise;
      items = [second];
      return first;
    }
    if (path === `${root}/second/activate`) return loser.promise;
    if (path.endsWith('/map')) return { floors: [], units: [] };
    return { items: path.startsWith(`${root}?`) ? items : [], total: items.length, pageSize: 25 };
  });
  workspace(<ResidentsPage />, api, 'BuildingManager');
  const section = within(screen.getByRole('region', { name: 'Lease drafts' }));
  const summaries = await section.findAllByText('Review draft for unit 101');
  summaries.forEach(summary => fireEvent.click(summary));
  const terms = (rent: string) => `Synthetic household, unit 101, 2035-01-01 to 2035-02-01, monthly rent ${rent}`;
  const firstForm = section.getByRole('form', { name: `Activate lease for ${terms('825.0049')}` });
  const secondForm = section.getByRole('form', { name: `Activate lease for ${terms('826.1235')}` });
  fireEvent.submit(firstForm);
  fireEvent.submit(secondForm);
  await act(async () => winner.resolve());
  await waitFor(() => expect(firstForm).not.toBeInTheDocument());
  expect(secondForm).not.toBeInTheDocument();
  expect(section.getByRole('group', { name: `Activation result for ${terms('825.0049')}` })).toHaveFocus();
  await act(async () => loser.reject(new ApiError(409, 'The requested lease overlaps an existing lease.')));
  expect(await section.findByText('The requested lease overlaps an existing lease.')).toBeVisible();
  expect(section.getByText(`Could not activate ${terms('826.1235')}.`)).toBeVisible();
});

test.each(['Administrator', 'BuildingManager'] as const)('%s sees existing leases beside resident names with scoped edit controls', async role => {
  const leases = [
    { id: 'existing', householdId: 'household', householdName: 'Existing household', unitId: 'unit', unitNumber: '101',
      residentNames: ['Synthetic resident', 'Synthetic co-resident'], from: '2026-12-03', until: '2099-01-03',
      monthlyRent: 1250, version: 'lease-version', cancelled: false },
    { id: 'cancelled', householdId: 'empty', householdName: 'Empty household', unitId: 'other', unitNumber: '102',
      residentNames: [], from: '2026-12-01', until: '2027-01-01', monthlyRent: 500, version: 'cancelled-version', cancelled: true },
  ];
  const api = vi.fn().mockImplementation(async (path: string) => path.includes('/buildings/building/leases?')
    ? { items: leases, total: leases.length, page: 1, pageSize: 25 }
    : path.endsWith('/map') ? { units: [], floors: [] } : { items: [], total: 0 });
  workspace(<ResidentsPage />, api, role);
  const section = screen.getByRole('region', { name: 'Existing leases' });
  const row = await within(section).findByRole('row', { name: /Synthetic resident, Synthetic co-resident/ });
  expect(within(row).getByText('Existing household')).toBeInTheDocument();
  expect(within(row).getByText('101')).toBeInTheDocument();
  expect(within(row).getByText('2026-12-03')).toBeInTheDocument();
  expect(within(row).getByText('2099-01-03')).toBeInTheDocument();
  expect(within(row).getByText('1,250.00')).toBeInTheDocument();
  expect(within(section).getByText('No household members recorded for this lease')).toBeInTheDocument();
  expect(within(section).getByText('Cancelled')).toBeInTheDocument();
  expect(within(section).queryAllByText('Change lease')).toHaveLength(role === 'BuildingManager' ? 2 : 0);
  if (role === 'Administrator') expect(within(section).queryByRole('form')).not.toBeInTheDocument();
});
test.each(['Resident', 'BuildingManager'] as const)('%s has separate view-only and record-only reading dialogs', async role => {
  const pending = Promise.withResolvers<void>();
  const api = vi.fn().mockImplementation(async (path: string, method?: string) => method === 'POST' ? pending.promise
    : path.startsWith('/billing/filter-options') ? { units: [], meterUtilities: [], tariffUtilities: [] }
    : path === '/settings/catalog' ? []
    : path.endsWith('/map') ? { units: [], floors: [] }
    : path.startsWith('/meters?') ? { items: [{ id: 'meter', serialNumber: 'Own water meter', utility: 'water', unitId: 'unit' }], total: 1 }
      : { items: [], total: 0 });
  workspace(<BillingPage />, api, role);
  const view = await screen.findByRole('button', { name: 'View readings' });
  const record = screen.getByRole('button', { name: 'Record reading' });
  expect(view).toHaveTextContent(/^View$/);
  expect(record).toHaveTextContent(/^Record$/);
  fireEvent.click(view);
  const history = await screen.findByRole('dialog', { name: 'Meter readings - Own water meter' });
  await within(history).findByText('No records found.');
  expect(within(history).queryByRole('form')).not.toBeInTheDocument();
  expect(within(history).queryByLabelText('Reading photo (optional)')).not.toBeInTheDocument();
  fireEvent.click(within(history).getByRole('button', { name: 'Close readings' }));
  const historyCalls = api.mock.calls.filter(([path]) => path.startsWith('/meters/meter/readings')).length;
  fireEvent.click(record);
  const form = await screen.findByRole('form', { name: 'Record meter reading' });
  expect(screen.getByRole('dialog', { name: 'Record meter reading - Own water meter' })).toBeVisible();
  expect(screen.queryByRole('columnheader', { name: 'Reading' })).not.toBeInTheDocument();
  expect(api.mock.calls.filter(([path]) => path.startsWith('/meters/meter/readings'))).toHaveLength(historyCalls);
  fireEvent.change(screen.getByLabelText('Reading period starts'), { target: { value: '2026-11-01' } });
  fireEvent.change(screen.getByLabelText('Reading period ends'), { target: { value: '2026-12-01' } });
  fireEvent.change(screen.getByLabelText('Reading date'), { target: { value: '2026-11-30' } });
  fireEvent.change(screen.getByLabelText('Cumulative reading'), { target: { value: '12' } });
  fireEvent.submit(form);
  await waitFor(() => expect(api).toHaveBeenCalledWith('/meters/meter/readings', 'POST', {
    date: '2026-11-30', value: 12, periodFrom: '2026-11-01', periodUntil: '2026-12-01',
  }));
  const dialog = screen.getByRole('dialog');
  expect(within(dialog).getByRole('button', { name: 'Close recording' })).toBeDisabled();
  fireEvent(dialog, new Event('cancel', { bubbles: true, cancelable: true }));
  expect(dialog).toBeInTheDocument();
  await act(async () => pending.resolve());
  await waitFor(() => expect(within(dialog).getByRole('button', { name: 'Close recording' })).toBeEnabled());
  fireEvent.click(within(dialog).getByRole('button', { name: 'Close recording' }));
  expect(record).toHaveFocus();
  if (role === 'Resident') {
    expect(api.mock.calls.some(([path]) => path.startsWith('/tariffs'))).toBe(false);
    expect(screen.queryByRole('form', { name: 'Add meter' })).not.toBeInTheDocument();
  }
});
test('reading history opens as a named modal and restores the trigger on close or Escape', async () => {
  const api = vi.fn(async (path: string) => path.endsWith('/map') ? { units: [], floors: [] }
    : path.startsWith('/billing/filter-options') ? { units: [], meterUtilities: [], tariffUtilities: [] }
    : path.startsWith('/meters?') ? { items: [
      { id: 'one', serialNumber: 'Meter One', utility: 'water', unitId: 'unit' },
      { id: 'two', serialNumber: 'Meter Two', utility: 'water', unitId: 'unit' },
    ], total: 2 } : { items: [], total: 0 });
  workspace(<BillingPage />, api, 'Resident');
  const triggers = await screen.findAllByRole('button', { name: 'View readings' });
  expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  triggers[0].focus();
  fireEvent.click(triggers[0]);
  const dialog = await screen.findByRole('dialog', { name: 'Meter readings - Meter One' });
  expect(dialog).toHaveFocus();
  expect(document.body.style.overflow).toBe('hidden');
  await within(dialog).findByText('No records found.');
  expect(within(dialog).queryByRole('form')).not.toBeInTheDocument();
  fireEvent.click(within(dialog).getByRole('button', { name: 'Close readings' }));
  expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  expect(triggers[0]).toHaveFocus();
  expect(document.body.style.overflow).not.toBe('hidden');
  fireEvent.click(triggers[1]);
  const next = await screen.findByRole('dialog', { name: 'Meter readings - Meter Two' });
  expect(within(next).queryByRole('form')).not.toBeInTheDocument();
  fireEvent(next, new Event('cancel', { bubbles: true, cancelable: true }));
  expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  expect(triggers[1]).toHaveFocus();
  const recordTriggers = screen.getAllByRole('button', { name: 'Record reading' });
  fireEvent.click(recordTriggers[0]);
  fireEvent.change(screen.getByLabelText('Cumulative reading'), { target: { value: '77' } });
  fireEvent.click(screen.getByRole('button', { name: 'Close recording' }));
  expect(recordTriggers[0]).toHaveFocus();
  fireEvent.click(recordTriggers[1]);
  const recording = screen.getByRole('dialog', { name: 'Record meter reading - Meter Two' });
  expect(within(recording).getByLabelText('Cumulative reading')).toHaveValue(null);
  expect(within(recording).getByLabelText('Reading photo (optional)')).toHaveAttribute('accept', 'image/png,image/jpeg');
  fireEvent(recording, new Event('cancel', { bubbles: true, cancelable: true }));
  expect(recordTriggers[1]).toHaveFocus();
});
test('reading modal retains recoverable loading errors and administrator read-only photo history', async () => {
  let fail = true;
  const api = vi.fn(async (path: string) => {
    if (path.startsWith('/billing/filter-options')) return { units: [], meterUtilities: [], tariffUtilities: [] };
    if (path.endsWith('/map')) return { units: [], floors: [] };
    if (path.startsWith('/meters?')) return { items: [
      { id: 'meter', serialNumber: 'Read only', utility: 'water' },
    ], total: 1 };
    if (path.startsWith('/meters/meter/readings')) {
      if (fail) throw new ApiError(403, 'Reading access denied');
      return { items: [{ id: 'reading', date: '2026-11-30', value: 12, photoContentType: 'image/png' }], total: 1, pageSize: 25 };
    }
    return { items: [], total: 0 };
  });
  workspace(<BillingPage />, api, 'Administrator');
  await screen.findByRole('button', { name: 'View readings' });
  expect(screen.queryByRole('button', { name: 'Record reading' })).not.toBeInTheDocument();
  fireEvent.click(screen.getByRole('button', { name: 'View readings' }));
  const dialog = await screen.findByRole('dialog');
  await within(dialog).findByRole('alert');
  expect(within(dialog).getByText('Reading access denied')).toBeInTheDocument();
  expect(within(dialog).queryByText('No records found.')).not.toBeInTheDocument();
  fail = false;
  fireEvent.click(within(dialog).getByRole('button', { name: 'Retry loading records' }));
  await within(dialog).findByRole('button', { name: 'Download reading photo 2026-11-30' });
  expect(within(dialog).queryByRole('form')).not.toBeInTheDocument();
});
test('reading modal wraps Tab and Shift+Tab between its visible enabled controls', async () => {
  const rect = new DOMRect(0, 0, 10, 10);
  const geometry = vi.spyOn(HTMLElement.prototype, 'getClientRects')
    .mockReturnValue(Object.assign([rect], { item: (index: number) => index === 0 ? rect : null }));
  try {
    const api = vi.fn(async (path: string) => path.endsWith('/map') ? { units: [], floors: [] }
      : path.startsWith('/billing/filter-options') ? { units: [], meterUtilities: [], tariffUtilities: [] }
      : path.startsWith('/meters?') ? { items: [
        { id: 'meter', serialNumber: 'Own meter', utility: 'water', unitId: 'unit' },
      ], total: 1 } : { items: [], total: 0 });
    workspace(<BillingPage />, api, 'Resident');
    fireEvent.click(await screen.findByRole('button', { name: 'Record reading' }));
    const dialog = screen.getByRole('dialog');
    const first = within(dialog).getByRole('button', { name: 'Close recording' });
    const last = within(dialog).getByRole('button', { name: 'Save' });
    first.focus();
    fireEvent.keyDown(first, { key: 'Tab', shiftKey: true });
    expect(last).toHaveFocus();
    fireEvent.keyDown(last, { key: 'Tab' });
    expect(first).toHaveFocus();
    dialog.focus();
    fireEvent.keyDown(dialog, { key: 'Tab', shiftKey: true });
    expect(last).toHaveFocus();
  } finally { geometry.mockRestore(); }
});
test('manager can edit floor and unit layouts through the scoped API', async () => {
  const map = {
    floors: [{ id: 'floor', number: 1, name: 'First floor' }],
    units: [{ id: 'unit', floorId: 'floor', number: '101', area: 70, x: 0, y: 0, width: 90, height: 90, isCommonSpace: false }],
    occupiedUnitIds: [], openWorkOrderUnitIds: [],
    unitStatuses: [{ unitId: 'unit', occupancy: 'Vacant', operationalState: 'Normal' }],
  };
  const api = vi.fn(async (path: string) => path.endsWith('/map') ? map :
    { items: path.startsWith('/buildings/building/units?') ? map.units : [], total: path.startsWith('/buildings/building/units?') ? 1 : 0, pageSize: 25 });
  workspace(<PropertiesPage />, api, 'BuildingManager');
  await screen.findByRole('img', { name: 'First floor unit layout' });
  fireEvent.change(screen.getByLabelText('Floor to edit'), { target: { value: 'floor' } });
  fireEvent.change(screen.getByLabelText('Updated floor name'), { target: { value: 'Renamed floor' } });
  fireEvent.submit(screen.getByRole('form', { name: 'Edit floor' }));
  await waitFor(() => expect(api).toHaveBeenCalledWith('/buildings/building/floors/floor', 'PUT', { name: 'Renamed floor', number: 1 }));
  await screen.findByLabelText('Updated floor name');
  fireEvent.change(screen.getByLabelText('Unit to edit'), { target: { value: 'unit' } });
  fireEvent.change(await screen.findByLabelText('Updated map x'), { target: { value: '20' } });
  fireEvent.change(screen.getByLabelText('Updated unit type'), { target: { value: 'Apartment' } });
  fireEvent.change(screen.getByLabelText('Updated room count'), { target: { value: '2' } });
  fireEvent.submit(screen.getByRole('form', { name: 'Edit unit and layout' }));
  await waitFor(() => expect(api).toHaveBeenCalledWith('/buildings/building/units/unit', 'PUT', {
    floorId: 'floor', number: '101', type: 'Apartment', rooms: 2, area: 70, x: 20, y: 0, width: 90, height: 90, isCommonSpace: false,
  }));
  expect(screen.queryByRole('form', { name: 'Create building' })).not.toBeInTheDocument();
});
test('manager can create a scoped household and attach a person', async () => {
  const api = vi.fn().mockImplementation(async (path: string) => path === '/households'
    ? { id: 'new-household', name: 'New household' } : path.endsWith('/map') ? { floors: [], units: [] }
      : path.includes('/people?') ? { items: [{ id: 'person', displayName: 'Synthetic person' }], total: 1 } : { items: [], total: 0 });
  workspace(<ResidentsPage />, api, 'BuildingManager');
  fireEvent.change(screen.getByLabelText('New household name'), { target: { value: 'New household' } });
  fireEvent.submit(screen.getByRole('form', { name: 'Create building household' }));
  await waitFor(() => expect(api).toHaveBeenCalledWith('/households', 'POST', { buildingId: 'building', name: 'New household' }));
  await waitFor(() => expect(screen.getByLabelText('Household for member')).toHaveValue('new-household'));
  expect(screen.getAllByRole('option', { name: 'New household' })).toHaveLength(2);
  expect((await screen.findAllByRole('option', { name: 'Synthetic person' })).length).toBeGreaterThan(0);
  fireEvent.change(screen.getByLabelText('Household member'), { target: { value: 'person' } });
  fireEvent.change(screen.getByLabelText('Member from'), { target: { value: '2026-12-01' } });
  fireEvent.submit(screen.getByRole('form', { name: 'Add household member' }));
  await waitFor(() => expect(api).toHaveBeenCalledWith('/households/new-household/members', 'POST', {
    personId: 'person', from: '2026-12-01', until: null,
  }));
});

describe('named-user role editor', () => {
  function roleApi(failLoad = false) {
    let grants = [{ id: 'resident-grant', role: 'Resident', buildingId: 'building' as string | null, version: 'AAAAAAAAAAE=' }];
    let enabled = true;
    return vi.fn().mockImplementation(async (path: string, method?: string, body?: { role: string; buildingId: string | null; version?: string; enabled?: boolean }) => {
      const resident = { id: 'resident-person', displayName: 'Test Resident', email: 'resident@example.invalid', phone: '+12025550100',
        version: 'AAAAAAAAAAE=', isResident: true, isOwner: false,
        account: { id: 'resident-account', enabled, version: enabled ? 'AAAAAAAAAAE=' : 'AAAAAAAAAAI=', userName: null } };
      const administrator = { ...resident, id: 'person', displayName: 'Test Administrator', isResident: false,
        account: { id: 'Administrator', enabled: true, version: 'AAAAAAAAAAE=', userName: null } };
      if (path.startsWith('/people?')) return { items: [path.includes('group=management') ? administrator : resident], total: 1, pageSize: 5 };
      if (path === '/people/resident-person') return resident;
      if (path === '/people/person') return administrator;
      if (path === '/accounts/resident-account/status' && method === 'PUT' && body) { enabled = body.enabled === true; return {}; }
      if (path === '/accounts/Administrator/roles') return [{ id: 'admin-grant', role: 'Administrator', buildingId: null }];
      if (path === '/accounts/resident-account/roles') {
        if (failLoad) throw new Error('Assigned roles could not be loaded.');
        if (method === 'POST' && body) { grants = [...grants, { id: `${body.role}-grant`, ...body, version: 'AAAAAAAAAAE=' }]; return {}; }
        return grants;
      }
      if (method === 'PUT' && body) {
        grants = grants.map(grant => path.endsWith(`/${grant.id}`) ? { ...grant, ...body, version: 'AAAAAAAAAAI=' } : grant);
        return {};
      }
      if (method === 'DELETE') { grants = grants.filter(g => !path.endsWith(`/${g.id}`)); return {}; }
      throw new Error(`Unexpected request: ${path}`);
    });
  }
  async function openPerson(name = 'Test Resident') {
    const close = screen.queryByRole('button', { name: 'Close contact' });
    if (close) fireEvent.click(close);
    await openDirectoryContact(name, name === 'Test Administrator' ? 'Management' : 'Residents');
    await screen.findByRole('heading', { name });
  }
  test('Manage roles stays in the contact dialog, grants scoped/global access, revokes, and closes without displaying IDs', async () => {
    vi.spyOn(window, 'confirm').mockReturnValue(true);
    const api = roleApi();
    workspace(<AdministrationPage />, api, 'Administrator');
    await openPerson();
    fireEvent.click(await screen.findByRole('button', { name: 'Manage roles for Test Resident' }));
    const dialog = screen.getByRole('dialog', { name: 'Test Resident' });
    expect(screen.getAllByRole('dialog')).toHaveLength(1);
    expect(await within(dialog).findByText('Resident · Synthetic building')).toBeInTheDocument();
    expect(screen.queryByText('resident-account')).not.toBeInTheDocument();
    expect(screen.queryByText('hidden-entra-reference')).not.toBeInTheDocument();
    expect(screen.queryByLabelText('Account ID')).not.toBeInTheDocument();
    fireEvent.change(within(dialog).getByLabelText('Role'), { target: { value: 'Technician' } });
    fireEvent.change(within(dialog).getByLabelText('Building'), { target: { value: 'building' } });
    fireEvent.submit(within(dialog).getByRole('form', { name: 'Grant Role' }));
    expect(await within(dialog).findByText('Technician · Synthetic building')).toBeInTheDocument();
    expect(api).toHaveBeenCalledWith('/accounts/resident-account/roles', 'POST', { role: 'Technician', buildingId: 'building' });
    fireEvent.change(within(dialog).getByLabelText('Role'), { target: { value: 'Administrator' } });
    expect(within(dialog).queryByLabelText('Building')).not.toBeInTheDocument();
    fireEvent.submit(within(dialog).getByRole('form', { name: 'Grant Role' }));
    expect(await within(dialog).findByText('Administrator · Global')).toBeInTheDocument();
    expect(api).toHaveBeenCalledWith('/accounts/resident-account/roles', 'POST', { role: 'Administrator', buildingId: null });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Revoke Technician for Synthetic building' }));
    await waitFor(() => expect(within(dialog).queryByText('Technician · Synthetic building')).not.toBeInTheDocument());
    expect(api).toHaveBeenCalledWith('/accounts/resident-account/roles/Technician-grant', 'DELETE');
    fireEvent(dialog, new Event('cancel'));
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    await openPerson('Test Administrator');
    fireEvent.click(await screen.findByRole('button', { name: 'Manage roles for Test Administrator' }));
    expect(await screen.findByRole('button', { name: 'Revoke Administrator for Global' })).toBeDisabled();
    fireEvent.click(screen.getByRole('button', { name: 'Close roles' }));
    expect(screen.queryByRole('region', { name: 'Manage roles for Test Administrator' })).not.toBeInTheDocument();
    expect(screen.getByRole('dialog', { name: 'Test Administrator' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Manage roles for Test Administrator' })).toHaveFocus();
    vi.restoreAllMocks();
  });
  test('role lookup failures are visible in the dialog and are not represented as an empty role list', async () => {
    workspace(<AdministrationPage />, roleApi(true), 'Administrator');
    await openPerson();
    fireEvent.click(await screen.findByRole('button', { name: 'Manage roles for Test Resident' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Assigned roles could not be loaded.');
    expect(screen.queryByText('No roles assigned.')).not.toBeInTheDocument();
  });
  test('an administrator can select a user, view and change their existing role, then save it', async () => {
    const api = roleApi();
    workspace(<AdministrationPage />, api, 'Administrator');
    await openPerson();
    fireEvent.click(await screen.findByRole('button', { name: 'Manage roles for Test Resident' }));
    expect(screen.queryByLabelText('User to manage')).not.toBeInTheDocument();
    const dialog = screen.getByRole('dialog', { name: 'Test Resident' });
    fireEvent.click(await within(dialog).findByRole('button', { name: 'Edit Resident for Synthetic building' }));
    expect(within(dialog).getByLabelText('Assigned role')).toHaveValue('Resident');
    expect(within(dialog).getByLabelText('Assigned building')).toHaveValue('building');
    fireEvent.change(within(dialog).getByLabelText('Assigned role'), { target: { value: 'Technician' } });
    fireEvent.submit(within(dialog).getByRole('form', { name: 'Edit assigned role' }));
    expect(await within(dialog).findByText('Technician · Synthetic building')).toBeInTheDocument();
    expect(api).toHaveBeenCalledWith('/accounts/resident-account/roles/resident-grant', 'PUT',
      { role: 'Technician', buildingId: 'building', version: 'AAAAAAAAAAE=' });
    expect(within(dialog).queryByText('Resident · Synthetic building')).not.toBeInTheDocument();
    expect(within(dialog).getByRole('status')).toHaveTextContent('Role changes saved.');
  });
  test('administrator can disable and re-enable a listed account without removing roles, but not their own account', async () => {
    vi.spyOn(window, 'confirm').mockReturnValue(true);
    const api = roleApi();
    workspace(<AdministrationPage />, api, 'Administrator');
    await openPerson();
    fireEvent.click(await screen.findByRole('button', { name: 'Disable account for Test Resident' }));
    expect(await screen.findByText("Test Resident's account is now disabled.")).toBeInTheDocument();
    expect(api).toHaveBeenCalledWith('/accounts/resident-account/status', 'PUT', { enabled: false, version: 'AAAAAAAAAAE=' });
    await openPerson('Test Administrator');
    expect(await screen.findByRole('button', { name: 'Disable account for Test Administrator' })).toBeDisabled();
    await openPerson();
    fireEvent.click(await screen.findByRole('button', { name: 'Manage roles for Test Resident' }));
    expect(await screen.findByText('Resident · Synthetic building')).toBeInTheDocument();
    expect(screen.queryByRole('form', { name: 'Grant Role' })).not.toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Close roles' }));
    fireEvent.click(screen.getByRole('button', { name: 'Enable account for Test Resident' }));
    expect(await screen.findByText("Test Resident's account is now enabled.")).toBeInTheDocument();
    expect(api).toHaveBeenCalledWith('/accounts/resident-account/status', 'PUT', { enabled: true, version: 'AAAAAAAAAAI=' });
    expect(await screen.findByRole('button', { name: 'Disable account for Test Resident' })).toBeEnabled();
    vi.restoreAllMocks();
  });
  test('a cancelled disable does not write and a failed disable remains visible without claiming success', async () => {
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false);
    const original = roleApi();
    const api = vi.fn().mockImplementation((path: string, method?: string, body?: unknown) =>
      path.endsWith('/status') ? Promise.reject(new Error('Account status could not be saved.')) : original(path, method, body));
    workspace(<AdministrationPage />, api, 'Administrator');
    await openPerson();
    fireEvent.click(await screen.findByRole('button', { name: 'Disable account for Test Resident' }));
    expect(api).not.toHaveBeenCalledWith('/accounts/resident-account/status', 'PUT', expect.anything());
    confirm.mockReturnValue(true);
    fireEvent.click(screen.getByRole('button', { name: 'Disable account for Test Resident' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Account status could not be saved.');
    expect(screen.queryByText("Test Resident's account is now disabled.")).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Disable account for Test Resident' })).toBeEnabled();
    vi.restoreAllMocks();
  });
});
test('administrator can create and disable configuration without changing a catalog identity', async () => {
  const api = vi.fn().mockImplementation(async (path: string) => path.endsWith('sla') ? []
    : [{ id: 'water', kind: 'UtilityType', name: 'water', enabled: true }]);
  workspace(<SettingsPage />, api, 'Administrator');
  fireEvent.click(await screen.findByRole('button', { name: 'Disable water' }));
  await waitFor(() => expect(api).toHaveBeenCalledWith('/settings/catalog/water', 'PUT', {
    kind: 'UtilityType', name: 'water', enabled: false,
  }));
  fireEvent.change(screen.getByLabelText('Configuration name'), { target: { value: 'plumbing' } });
  fireEvent.submit(screen.getByRole('form', { name: 'Add category or utility type' }));
  await waitFor(() => expect(api).toHaveBeenCalledWith('/settings/catalog', 'POST', {
    kind: 'Category', name: 'plumbing', enabled: true,
  }));
});

test('Settings focuses the SLA auto-close field when the API rejects it', async () => {
  const api = vi.fn(async (path: string, method?: string) => {
    if (method === 'PUT') throw new ApiError(400, 'Validation failed.', undefined, {
      AutoCloseHours: ['Enter a valid auto-close interval.'],
    });
    return path === '/settings/sla' ? [{ priority: 'Normal', hours: 72, autoCloseHours: 72 }] : [];
  });
  workspace(<SettingsPage />, api, 'Administrator');
  const form = within(await screen.findByRole('form', { name: 'Normal priority' }));
  const autoClose = form.getByRole('spinbutton', { name: 'Auto-close after resolution (hours)' });
  fireEvent.click(form.getByRole('button', { name: 'Save' }));

  await waitFor(() => expect(autoClose).toHaveFocus());
  expect(autoClose).toHaveAccessibleDescription('Enter a valid auto-close interval.');
});
