import React from 'react';
import { readFileSync, writeFileSync } from 'node:fs';
import { render, screen } from '@testing-library/react';
import { Application } from './context';
import { AuditPage } from './pages';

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
