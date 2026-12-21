import React, { useEffect, useId, useRef, useState } from 'react';
import { all, useApplication } from './context';
import { ErrorMessage, Field, useLoad } from './ui';
import type { Unit } from './types';

export function RestoreUnitDialog({ opener, excludedIds, onRestore, onClose }: {
  opener: React.RefObject<HTMLButtonElement | null>; excludedIds: string[];
  onRestore: (unit: Unit) => void; onClose: () => void;
}) {
  const { api, buildingId } = useApplication();
  const dialog = useRef<HTMLDialogElement>(null);
  const titleId = useId();
  const [selectedId, setSelectedId] = useState('');
  const [retry, setRetry] = useState(0);
  const units = useLoad(() => all(api, `/buildings/${buildingId}/units?includeArchived=true`), [api, buildingId, retry]);
  const archived = units.data?.filter(unit => unit.deletedAt && !excludedIds.includes(unit.id));
  const selected = archived?.find(unit => unit.id === selectedId);
  useEffect(() => {
    const element = dialog.current!;
    const trigger = opener.current;
    const overflow = document.body.style.overflow;
    element.showModal();
    element.focus();
    document.body.style.overflow = 'hidden';
    return () => {
      element.close();
      document.body.style.overflow = overflow;
      if (trigger?.isConnected) trigger.focus();
    };
  }, [opener]);
  return <dialog ref={dialog} className="contact-dialog" aria-labelledby={titleId} tabIndex={-1}
    onCancel={event => { event.preventDefault(); onClose(); }}>
    <h2 id={titleId}>Restore removed unit</h2>
    <p>Restore the original unit with the same leases, occupancy, ownership, repair and billing history.
      Place it on this floor, then Save layout. This does not reactivate old leases, meters or work orders.</p>
    {units.loading && <p role="status">Loading removed units...</p>}
    <ErrorMessage error={units.error} />
    {!!units.error && <button type="button" onClick={() => setRetry(value => value + 1)}>Retry removed units</button>}
    {!units.loading && !units.error && archived?.length === 0 && <p>No removed units are available to restore.</p>}
    {!!archived?.length && <Field label="Removed unit"><select value={selectedId} onChange={event => setSelectedId(event.target.value)}>
      <option value="">Select the original unit</option>
      {archived.map(unit => <option key={unit.id} value={unit.id}>
        {unit.number} — removed {unit.deletedAt?.slice(0, 10)} — {unit.id}
      </option>)}
    </select></Field>}
    <div className="inline-fields">
      <button type="button" disabled={!selected || units.loading || !!units.error} onClick={() => { if (selected) onRestore(selected); }}>Restore to floor</button>
      <button type="button" onClick={onClose}>Cancel</button>
    </div>
  </dialog>;
}
