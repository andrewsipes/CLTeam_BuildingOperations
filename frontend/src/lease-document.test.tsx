import React from 'react';
import { fireEvent, render, screen, within } from '@testing-library/react';
import { ApiError } from './api';
import { Application } from './context';
import { LeaseDocument } from './lease-document';
import type { Api } from './types';

const path = '/leases/lease/document';
const empty = { documentId: null, canUpload: false };
const available = { documentId: 'pdf', canUpload: false };

function workspace(api: Api, download = vi.fn()) {
  return <Application.Provider value={{
    api, download, profile: { id: 'user', personId: 'person', roles: [] },
    buildings: [], buildingId: 'building', revision: 0, unreadCount: 0, refresh: vi.fn(),
  }}><LeaseDocument leaseId="lease" /></Application.Provider>;
}

function openDocument() {
  const disclosure = screen.getByText('Signed lease PDF').closest('details')!;
  disclosure.open = true;
  fireEvent(disclosure, new Event('toggle'));
}

test('metadata failure can be retried into an empty read-only view', async () => {
  const api = vi.fn().mockRejectedValueOnce(new ApiError(503, 'Metadata unavailable.')).mockResolvedValueOnce(empty);
  render(workspace(api));
  expect(api).not.toHaveBeenCalled();
  openDocument();
  expect(await screen.findByRole('alert')).toHaveTextContent('Metadata unavailable.');
  expect(screen.queryByText('No signed PDF attached.')).not.toBeInTheDocument();
  fireEvent.click(screen.getByRole('button', { name: 'Try again' }));
  expect(await screen.findByText('No signed PDF attached.')).toBeVisible();
  expect(screen.queryByRole('form', { name: 'Attach signed lease PDF' })).not.toBeInTheDocument();
  expect(screen.queryByRole('alert')).not.toBeInTheDocument();
  expect(api.mock.calls).toEqual([[`${path}/metadata`], [`${path}/metadata`]]);
});

test('a failed download reports the error and restores the download action', async () => {
  const download = vi.fn().mockRejectedValueOnce(new Error('Download unavailable.')).mockResolvedValueOnce(undefined);
  render(workspace(vi.fn().mockResolvedValue(available), download));
  openDocument();
  const button = await screen.findByRole('button', { name: 'Download signed PDF' });
  fireEvent.click(button);
  expect(await screen.findByRole('alert')).toHaveTextContent('Download unavailable.');
  expect(button).toBeEnabled();
  fireEvent.click(button);
  expect(screen.queryByRole('alert')).not.toBeInTheDocument();
  expect(download.mock.calls).toEqual([[path, 'lease-pdf.pdf'], [path, 'lease-pdf.pdf']]);
});

test.each([0, 2_097_153])('a %i-byte file gets an inline error without submitting', async size => {
  const api = vi.fn().mockResolvedValue({ ...empty, canUpload: true });
  render(workspace(api));
  openDocument();
  const form = await screen.findByRole('form', { name: 'Attach signed lease PDF' });
  const file = new File([new Uint8Array(size)], 'synthetic.pdf', { type: 'application/pdf' });
  fireEvent.change(within(form).getByLabelText('PDF document'), { target: { files: [file] } });
  // jsdom does not populate native FormData from a simulated file picker.
  const picker = vi.spyOn(FormData.prototype, 'get').mockReturnValue(file);
  try {
    fireEvent.submit(form);
    expect(await within(form).findByText('Choose a PDF document up to 2 MiB.')).toBeVisible();
    expect(within(form).getByLabelText('PDF document')).toHaveFocus();
    expect(api.mock.calls).toEqual([[`${path}/metadata`]]);
  } finally {
    picker.mockRestore();
  }
});

test('a failed upload keeps the same file control during reconciliation, but not across API scopes', async () => {
  const pending = Promise.withResolvers<typeof empty>();
  const api = vi.fn().mockResolvedValueOnce({ ...empty, canUpload: true })
    .mockRejectedValueOnce(new Error('Upload unavailable.')).mockReturnValueOnce(pending.promise);
  const { rerender } = render(workspace(api));
  openDocument();
  const input = await screen.findByLabelText<HTMLInputElement>('PDF document');
  const file = new File(['synthetic'], 'synthetic.pdf', { type: 'application/pdf' });
  const picker = vi.spyOn(FormData.prototype, 'get').mockReturnValue(file);
  try {
    fireEvent.change(input, { target: { files: [file] } });
    input.focus();
    fireEvent.submit(screen.getByRole('form', { name: 'Attach signed lease PDF' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Upload unavailable.');
    expect(screen.getByRole('status')).toHaveTextContent('Loading lease document...');
    expect(screen.getByLabelText('PDF document')).toBe(input);
    expect(input.files?.[0]).toBe(file);
    expect(input).toHaveFocus();

    pending.resolve({ ...empty, canUpload: true });
    await screen.findByRole('button', { name: 'Attach PDF' });
    expect(screen.getByLabelText('PDF document')).toBe(input);
    rerender(workspace(vi.fn().mockResolvedValue(empty)));
    expect(screen.queryByLabelText('PDF document')).not.toBeInTheDocument();
    expect(await screen.findByText('No signed PDF attached.')).toBeVisible();
  } finally {
    picker.mockRestore();
  }
});
