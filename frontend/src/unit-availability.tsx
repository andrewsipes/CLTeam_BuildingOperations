import React, { useState } from 'react';
import type { FieldErrors } from './api';
import { useApplication } from './context';
import { ActionForm, ErrorMessage, Field, text, useLoad } from './ui';
import { put, read, type ReadResult } from './workspace-api';

type Availability = ReadResult<`/buildings/${string}/units/${string}/availability`>;

export function UnitAvailabilityEditor({ buildingId, unitId }: { buildingId: string; unitId: string }) {
  const { api, revision } = useApplication();
  const [attempt, setAttempt] = useState(0);
  const path = `/buildings/${buildingId}/units/${unitId}/availability` as const;
  const state = useLoad(() => read(api, path), [api, path, revision, attempt]);
  const reload = () => setAttempt(value => value + 1);
  return <section aria-label="Unit availability">
    {state.loading && <p role="status">Loading unit availability...</p>}
    <ErrorMessage error={state.error} />
    {!state.data && <button type="button" onClick={reload}>
      Reload availability (discard unsaved changes)
    </button>}
    {state.data && <AvailabilityForm key={state.data.version} value={state.data} buildingId={buildingId} unitId={unitId} onReload={reload} />}
  </section>;
}

function AvailabilityForm({ value, buildingId, unitId, onReload }: {
  value: Availability; buildingId: string; unitId: string; onReload: () => void;
}) {
  const { api, refresh } = useApplication();
  const [unavailable, setUnavailable] = useState(value.isUnavailable);
  return <ActionForm title="Set unit availability" onSuccess={refresh}
    validate={(form): FieldErrors => unavailable && !text(form, 'reason').trim() ? { reason: ['Enter a reason for unavailability.'] } : {}}
    onSubmit={form => put(api, `/buildings/${buildingId}/units/${unitId}/availability`, {
      isUnavailable: unavailable, reason: unavailable ? text(form, 'reason').trim() : null, version: value.version,
    })}>
    <button type="button" onClick={onReload}>Reload availability (discard unsaved changes)</button>
    <p>Occupancy and repair states are calculated, not edited here. Clearing Unavailable reveals the current repair state.</p>
    <Field label="Unavailable" errorKey="isUnavailable">
      <input type="checkbox" checked={unavailable} onChange={event => setUnavailable(event.target.checked)} />
    </Field>
    <Field label="Unavailability reason" errorKey="reason">
      <textarea name="reason" defaultValue={value.reason || ''} required={unavailable} disabled={!unavailable} maxLength={500} />
    </Field>
    <p>The reason is visible only to property staff. This does not cancel leases, move residents out, or close repairs.</p>
  </ActionForm>;
}
