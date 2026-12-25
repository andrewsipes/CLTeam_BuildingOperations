import React, { useState } from 'react';
import { ApiError, type FieldErrors } from './api';
import { useApplication } from './context';
import type { Meter } from './types';
import { ActionForm, ErrorMessage, Field, number, text, today } from './ui';
import { post } from './workspace-api';
import { BillingDialog } from './billing-dialog';
import { BillingRecords } from './billing-records';

async function optionalPhoto(data: FormData): Promise<string | undefined> {
  const file = data.get('photo');
  if (!(file instanceof File) || !file.name && file.size === 0) return;
  if (file.size === 0 || file.size > 2_097_152 ||
    file.type && !['image/png', 'image/jpeg'].includes(file.type))
    throw new ApiError(400, 'Choose a PNG or JPEG photo up to 2 MiB.', undefined,
      { photo: ['Choose a PNG or JPEG photo up to 2 MiB.'] });
  return new Promise((resolve, reject) => {
    const reader = new FileReader();
    reader.onload = () => {
      if (typeof reader.result !== 'string' || !reader.result.includes(','))
        reject(new Error('The photo could not be read. Choose it again.'));
      else resolve(reader.result.slice(reader.result.indexOf(',') + 1));
    };
    reader.onerror = () => reject(new Error('The photo could not be read. Choose it again.'));
    reader.onabort = () => reject(new Error('Photo selection was cancelled. Choose it again.'));
    reader.readAsDataURL(file);
  });
}

export function MeterReadingsDialog({ meter, opener, mode, onClose, onRecorded }: {
  meter: Meter; opener: React.RefObject<HTMLButtonElement | null>; mode: 'view' | 'record'; onClose: () => void;
  onRecorded?: () => void;
}) {
  const { api, revision, refresh, download } = useApplication();
  const [pending, setPending] = useState(false);
  const [downloadError, setDownloadError] = useState<unknown>();
  return <BillingDialog title={`${mode === 'view' ? 'Meter readings' : 'Record meter reading'} - ${meter.serialNumber}`}
    opener={opener} busy={pending} onClose={onClose} closeLabel={mode === 'view' ? 'Close readings' : 'Close recording'}>
    <p>{meter.utility} · {meter.unitOfMeasure || 'Unknown unit of measure'}</p>
    {mode === 'view' && <>
    <ErrorMessage error={downloadError} />
    <BillingRecords title="Readings" api={api} revision={revision} path={`/meters/${meter.id}/readings`}
      dateFilter={{ label: 'Reading date', value: r => r.date }}
      searchText={r => `${r.date} ${r.periodFrom || 'Unknown'} ${r.periodUntil || ''} ${r.value} ${r.photoContentType || 'No photo'}`}
      facets={[{ name: 'photo', value: r => r.photoContentType ? 'With photo' : 'No photo' }]}
      columns={['Date', 'Period', 'Reading', 'Photo']}>
      {r => <><td>{r.date}</td>
        <td>{r.periodFrom && r.periodUntil ? `${r.periodFrom} to ${r.periodUntil}` : 'Unknown historical period'}</td>
        <td>{r.value}</td><td>{r.photoContentType
          ? <button type="button" aria-label={`Download reading photo ${r.date}`} onClick={() => {
            setDownloadError(undefined);
            download(`/meters/${meter.id}/readings/${r.id}/photo`,
              `meter-reading-${r.date}.${r.photoContentType === 'image/png' ? 'png' : 'jpg'}`).catch(setDownloadError);
          }}>Download photo</button> : 'No photo'}</td></>}
    </BillingRecords>
    </>}
    {mode === 'record' && <ActionForm title="Record meter reading" onSuccess={() => { onRecorded?.(); refresh(); }} onPendingChange={setPending}
      validate={(data): FieldErrors => {
        const from = text(data, 'periodFrom'), until = text(data, 'periodUntil'), date = text(data, 'date');
        if (from >= until || Date.parse(until) - Date.parse(from) > 366 * 86_400_000)
          return { periodUntil: ['Use a positive period of at most 366 days.'] };
        if (date <= from || date > until) return { date: ['The reading must be after the start and on or before the end.'] };
        return {};
      }}
      onSubmit={async data => {
        const photo = await optionalPhoto(data);
        return post(api, `/meters/${meter.id}/readings`, {
          date: text(data, 'date'), value: number(data, 'value'),
          periodFrom: text(data, 'periodFrom'), periodUntil: text(data, 'periodUntil'),
          ...(photo ? { photo } : {}),
        });
      }}>
      <Field label="Reading period starts" errorKey="periodFrom"><input name="periodFrom" type="date" required /></Field>
      <Field label="Reading period ends" errorKey="periodUntil"><input name="periodUntil" type="date" required /></Field>
      <Field label="Reading date"><input name="date" type="date" max={today()} required /></Field>
      <Field label="Cumulative reading"><input name="value" type="number" min="0" max="1000000000" step="0.0001" required /></Field>
      <Field label="Reading photo (optional)" errorKey="photo"><input name="photo" type="file" accept="image/png,image/jpeg" /></Field>
      <p>PNG or JPEG, up to 2 MiB. Avoid including people or personal details. The photo is saved with the reading.</p>
    </ActionForm>}
  </BillingDialog>;
}
