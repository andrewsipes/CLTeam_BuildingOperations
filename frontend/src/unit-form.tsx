import React, { useState } from 'react';
import { Field, number, text } from './ui';
import type { Unit } from './types';

const unitTypes = ['Apartment', 'Commercial', 'Storage', 'Parking'] as const;
export function unitAttributes(form: FormData) {
  if (form.get('shared') === 'on') return { isCommonSpace: true, type: null, rooms: null };
  const type = unitTypes.find(value => value === text(form, 'type'));
  if (!type) throw new Error('Select a unit type.');
  return { isCommonSpace: false, type, rooms: number(form, 'rooms') };
}

type Classification = Pick<Unit, 'isCommonSpace' | 'type' | 'rooms'>;
export function UnitAttributes({ unit, value, onChange, onSharedChange }: {
  unit?: Unit; value?: Classification; onChange?: (value: Classification) => void;
  onSharedChange?: (shared: boolean) => void;
}) {
  const [shared, setShared] = useState(unit?.isCommonSpace ?? false);
  const isShared = value?.isCommonSpace ?? shared;
  return <>
    <Field label={unit ? 'Updated shared space' : 'Shared space'} errorKey="isCommonSpace">
      <input name="shared" type="checkbox" checked={isShared} onChange={event => {
        setShared(event.target.checked); onSharedChange?.(event.target.checked);
        if (value) onChange?.({ ...value, isCommonSpace: event.target.checked });
      }} />
    </Field>
    {isShared ? <p>Enter a common-area label such as Stairwell, Basement, Elevator or Roof. Type and rooms do not apply.</p> : <>
      <Field label={unit ? 'Updated unit type' : 'Unit type'} errorKey="type">
        <select name="type" defaultValue={value ? undefined : unit ? unit.type || '' : 'Apartment'}
          value={value ? value.type || '' : undefined} onChange={event => {
            const type = unitTypes.find(type => type === event.target.value);
            if (value) onChange?.({ ...value, type: type ?? null });
          }} required>
          <option value="">Select a unit type</option>{unitTypes.map(type => <option key={type}>{type}</option>)}
        </select>
      </Field>
      <Field label={unit ? 'Updated room count' : 'Room count'} errorKey="rooms">
        <input name="rooms" type="number" defaultValue={value ? undefined : unit ? unit.rooms ?? '' : 0}
          value={value ? value.rooms ?? '' : undefined} onChange={event => {
            if (value) onChange?.({ ...value, rooms: event.target.value === '' ? null : Number(event.target.value) });
          }} min="0" max="1000" step="1" required />
      </Field>
    </>}
  </>;
}
