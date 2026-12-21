import React, { useEffect, useId, useRef, useState } from 'react';
import { Field } from './ui';
import type { LayoutFeature } from './types';
import { featureKindLabel as kindLabel, fixedLayoutSize, hasFixedFeatureSize } from './layout-kind';

const kinds = ['Stairwell', 'Elevator', 'Corridor', 'Wall'] as const;
const defaultSize = (kind: LayoutFeature['kind']) => hasFixedFeatureSize(kind)
  ? fixedLayoutSize : { width: 60, height: 40 };
export type StructuralFeatureOptions = Pick<LayoutFeature, 'kind' | 'label' | 'quarterTurns' | 'width' | 'height'>;

export function StructuralFeatureFields({ value, onChange }: {
  value: Pick<LayoutFeature, 'kind' | 'label' | 'quarterTurns'>;
  onChange: (value: Partial<StructuralFeatureOptions>) => void;
}) {
  return <>
    <Field label="Feature kind"><select name="kind" value={value.kind} onChange={event => {
      const kind = kinds.find(kind => kind === event.target.value);
      if (kind) onChange({ kind, ...(hasFixedFeatureSize(kind) ? fixedLayoutSize : {}),
        ...([kindLabel(value.kind), 'Stairwell', 'Stairs / stairwell'].includes(value.label) ? { label: kindLabel(kind) } : {}) });
    }}>{kinds.map(kind => <option key={kind} value={kind}>{kindLabel(kind)}</option>)}</select></Field>
    <Field label="Feature label"><input name="label" required maxLength={100} value={value.label}
      onChange={event => onChange({ label: event.target.value })} /></Field>
    <Field label="Feature rotation"><select name="quarterTurns" value={value.quarterTurns}
      onChange={event => onChange({ quarterTurns: Number(event.target.value) })}>
      {[0, 1, 2, 3].map(turns => <option key={turns} value={turns}>{turns * 90} degrees</option>)}
    </select></Field>
  </>;
}

export function StructuralFeatureDialog({ opener, onAdd, onClose }: {
  opener: React.RefObject<HTMLButtonElement | null>;
  onAdd: (options: StructuralFeatureOptions) => void; onClose: () => void;
}) {
  const dialog = useRef<HTMLDialogElement>(null);
  const titleId = useId();
  const [value, setValue] = useState<StructuralFeatureOptions>({
    kind: 'Corridor', label: 'Corridor', quarterTurns: 0, ...defaultSize('Corridor'),
  });
  const [error, setError] = useState('');
  useEffect(() => {
    const element = dialog.current!;
    const trigger = opener.current;
    const overflow = document.body.style.overflow;
    element.showModal();
    element.querySelector('select')?.focus();
    document.body.style.overflow = 'hidden';
    return () => {
      element.close();
      document.body.style.overflow = overflow;
      if (trigger?.isConnected) trigger.focus();
    };
  }, [opener]);
  return <dialog ref={dialog} className="contact-dialog" aria-labelledby={titleId}
    onCancel={event => { event.preventDefault(); onClose(); }}>
    <h2 id={titleId}>Add structural feature</h2>
    <p>Choose an object and update its fields, then add it to the floor and drag it into place.
      These dimensions are layout units, not square metres. Only Save layout writes to the database.</p>
    <form aria-label="Structural feature options" onSubmit={event => {
      event.preventDefault();
      if (!event.currentTarget.reportValidity()) return;
      if (!value.label.trim()) { setError('Enter a feature label.'); return; }
      onAdd({ ...value, label: value.label.trim() });
    }}>
      <StructuralFeatureFields value={value} onChange={patch => setValue(current => {
        const size = defaultSize(patch.kind || current.kind);
        return { ...current, ...patch, ...(patch.kind ? size : {}) };
      })} />
      {hasFixedFeatureSize(value.kind) ? <p>Fixed size: 90 × 80 layout units. You can move and rotate this object.</p> :
        (['width', 'height'] as const).map(field => <Field key={field} label={`Feature ${field} (layout units)`}>
        <input name={field} type="number" step="0.0001" min="0.0001" max="1000000" required
          value={Number.isFinite(value[field]) ? value[field] : ''}
          onChange={event => {
            setValue(current => ({ ...current, [field]: event.target.valueAsNumber }));
          }} />
      </Field>)}
      {error && <p role="alert">{error}</p>}
      <div className="inline-fields">
        <button type="submit">Add to floor</button>
        <button type="button" onClick={onClose}>Cancel</button>
      </div>
    </form>
  </dialog>;
}
