import React from 'react';
import { readFileSync, writeFileSync } from 'node:fs';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { Application } from './context';
import { AuditPage } from './pages';
import type { Profile } from './types';

test('audit viewer exposes UTC, identity, entity, outcome, change set and correlation without interpreting markup', async () => {
  const changes = '{"before":{"Status":"Submitted"},"after":{"Status":"Triaged"},"note":"<script>unsafe</script>"}';
  const api = vi.fn().mockResolvedValue({
    items: [{
      id: 'audit', action: 'work_order.transitioned', actorId: 'account', actorType: 'Account',
      actorName: 'Synthetic manager', entityType: 'WorkOrder', resourceId: 'work',
      at: '2026-12-08T12:00:00+02:00', outcome: 'Success', changesJson: changes, correlationId: 'request-123',
    }, {
      id: 'rejected', action: 'session.signed_in', actorId: null, actorType: 'Anonymous',
      actorName: 'Anonymous', entityType: 'OperationAttempt', resourceId: 'attempt',
      at: '2026-12-08T10:01:00Z', outcome: 'Failure', changesJson: '{"committed":false}', correlationId: 'request-456',
    }],
    total: 2, pageNumber: 1, pageSize: 25,
  });
  const { container } = render(<Application value={{
    api, profile: { id: 'admin', personId: 'person', roles: [{ id: 'role', role: 'Administrator', buildingId: null, version: '' }] },
    buildings: [], buildingId: '', revision: 0, unreadCount: 0, refresh: vi.fn(), download: vi.fn(),
  }}><AuditPage /></Application>);
  expect(await screen.findByRole('cell', { name: /Synthetic manager/ })).toBeInTheDocument();
  expect(screen.getByRole('cell', { name: /WorkOrder.*work/ })).toBeInTheDocument();
  for (const value of ['2026-12-08T10:00:00.000Z', 'account', 'work', 'Success', 'Failure', 'request-123', 'request-456'])
    expect(screen.getByText(value)).toBeInTheDocument();
  expect(screen.getByText(changes)).toBeInTheDocument();
  expect(container.querySelector('script')).toBeNull();
  expect(screen.getByText(/Historical fields marked Unknown/)).toBeInTheDocument();
  expect(api).toHaveBeenCalledWith('/audit?page=1&pageSize=25');
  if (process.env.AUDIT_CAPTURE_HTML) {
    const css = readFileSync('src/App.css', 'utf8');
    writeFileSync(process.env.AUDIT_CAPTURE_HTML, `<!doctype html><html lang="en"><head><meta charset="utf-8">
      <title>M7-01 audit viewer fixture</title><style>${css}main{padding:2rem}</style></head>
      <body><main><p>Automated component fixture: synthetic records, not a deployed environment.</p>
      ${container.innerHTML.replaceAll('<details>', '<details open>')}</main></body></html>`);
  }
});

function renderViewer(api = vi.fn().mockResolvedValue({ items: [], total: 60, pageNumber: 1, pageSize: 25 }), buildingId = '') {
    const profile: Profile = { id: 'admin', personId: 'person', roles: [{ id: 'role', role: 'Administrator', buildingId: null, version: '' }] };
    const value = {
      api, profile,
      buildings: [{ id: 'building-a', name: 'Synthetic building', address: '', version: '' }],
      buildingId, revision: 0, unreadCount: 0, refresh: vi.fn(), download: vi.fn(),
    };
    return { ...render(<Application value={value}><AuditPage /></Application>), api, value };
  }

  test('visible combined filters use the server and reset pagination with inclusive UTC dates', async () => {
    const { api } = renderViewer();
    await waitFor(() => expect(api).toHaveBeenLastCalledWith('/audit?page=1&pageSize=25'));
    fireEvent.click(await screen.findByRole('button', { name: 'Next' }));
    await waitFor(() => expect(api).toHaveBeenLastCalledWith('/audit?page=2&pageSize=25'));
    const entityId = '30000000-0000-0000-0000-000000000001';
    for (const [label, value] of [
      ['Entity type', 'WorkOrder'], ['Entity ID', entityId], ['Actor', 'Synthetic manager'],
      ['Action contains', 'work_order.'], ['From date (UTC)', '2026-12-01'], ['Through date (UTC)', '2026-12-08'],
      ['Search audit metadata', 'request-123'], ['Audit order', 'oldest'],
    ]) fireEvent.change(screen.getByLabelText(label), { target: { value } });
    expect(api).toHaveBeenCalledTimes(2);
    fireEvent.submit(screen.getByRole('form', { name: 'Audit filters' }));
    await waitFor(() => expect(api).toHaveBeenCalledTimes(3));
    const url = new URL(api.mock.calls[2][0], 'https://localhost');
    for (const [key, value] of Object.entries({
      entityType: 'WorkOrder', entityId, actor: 'Synthetic manager', action: 'work_order.',
      from: '2026-12-01T00:00:00.000Z', until: '2026-12-09T00:00:00.000Z',
      search: 'request-123', sort: 'oldest', page: '1', pageSize: '25',
    })) expect(url.searchParams.get(key)).toBe(value);
    fireEvent.click(await screen.findByRole('button', { name: 'Next' }));
    await waitFor(() => expect(api).toHaveBeenCalledTimes(4));
    expect(new URL(api.mock.calls[3][0], 'https://localhost').searchParams.get('actor')).toBe('Synthetic manager');
    fireEvent.change(screen.getByLabelText('Audit records per page'), { target: { value: '50' } });
    await waitFor(() => expect(api).toHaveBeenCalledTimes(5));
    expect(api.mock.calls[4][0]).toContain('page=1&pageSize=50');
    fireEvent.click(screen.getByRole('button', { name: 'Clear filters' }));
    await waitFor(() => expect(api).toHaveBeenLastCalledWith('/audit?page=1&pageSize=50'));
    expect(screen.getByLabelText('Actor')).toHaveValue('');
  });

  test('date validation does not fetch and same-day ranges include the whole UTC day', async () => {
    const { api } = renderViewer();
    await screen.findByText('No records found.');
    fireEvent.change(screen.getByLabelText('From date (UTC)'), { target: { value: '2026-12-08' } });
    fireEvent.change(screen.getByLabelText('Through date (UTC)'), { target: { value: '2026-12-07' } });
    fireEvent.submit(screen.getByRole('form', { name: 'Audit filters' }));
    expect(screen.getByRole('alert')).toHaveTextContent('through date must be on or after');
    expect(api).toHaveBeenCalledTimes(1);
    fireEvent.change(screen.getByLabelText('Through date (UTC)'), { target: { value: '2026-12-08' } });
    fireEvent.submit(screen.getByRole('form', { name: 'Audit filters' }));
    await waitFor(() => expect(api).toHaveBeenCalledTimes(2));
    expect(new URL(api.mock.calls[1][0], 'https://localhost').searchParams.get('until')).toBe('2026-12-09T00:00:00.000Z');
    expect(screen.queryByRole('alert')).not.toBeInTheDocument();
  });

  test('clearing an already empty query and reapplying a query both return to page one', async () => {
    const { api } = renderViewer();
    await screen.findByText('No records found.');
    fireEvent.click(screen.getByRole('button', { name: 'Next' }));
    await waitFor(() => expect(api).toHaveBeenLastCalledWith('/audit?page=2&pageSize=25'));
    fireEvent.click(screen.getByRole('button', { name: 'Clear filters' }));
    await waitFor(() => expect(api).toHaveBeenLastCalledWith('/audit?page=1&pageSize=25'));
    fireEvent.click(screen.getByRole('button', { name: 'Next' }));
    await waitFor(() => expect(api).toHaveBeenLastCalledWith('/audit?page=2&pageSize=25'));
    fireEvent.submit(screen.getByRole('form', { name: 'Audit filters' }));
    await waitFor(() => expect(api).toHaveBeenLastCalledWith('/audit?page=1&pageSize=25'));
  });

  test('administrator can browse unscoped events and scope changes reset pagination', async () => {
    const { api, rerender, value } = renderViewer(undefined, 'building-a');
    await screen.findByText('No records found.');
    fireEvent.click(screen.getByRole('button', { name: 'Next' }));
    await waitFor(() => expect(api).toHaveBeenLastCalledWith('/audit?buildingId=building-a&page=2&pageSize=25'));
    fireEvent.change(screen.getByLabelText('Audit building'), { target: { value: '' } });
    await waitFor(() => expect(api).toHaveBeenLastCalledWith('/audit?page=1&pageSize=25'));
    rerender(<Application value={{ ...value, profile: { ...value.profile,
      roles: [{ id: 'manager-role', role: 'BuildingManager', buildingId: 'building-a', version: '' }] } }}>
      <AuditPage /></Application>);
    await waitFor(() => expect(api).toHaveBeenLastCalledWith('/audit?buildingId=building-a&page=1&pageSize=25'));
    expect(screen.queryByLabelText('Audit building')).not.toBeInTheDocument();
  });

  test('request errors are visible and cannot show stale records from the previous filter', async () => {
    const api = vi.fn().mockResolvedValueOnce({ items: [], total: 0, pageNumber: 1, pageSize: 25 })
      .mockRejectedValueOnce(new Error('Synthetic audit request failed'));
    renderViewer(api);
    await screen.findByText('No records found.');
    expect(screen.getByRole('button', { name: 'Next' })).toBeDisabled();
    fireEvent.change(screen.getByLabelText('Action contains'), { target: { value: 'lease' } });
    fireEvent.submit(screen.getByRole('form', { name: 'Audit filters' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Synthetic audit request failed');
    expect(screen.queryByText('No records found.')).not.toBeInTheDocument();
  });
