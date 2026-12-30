import React, { useEffect, useId, useRef, useState } from 'react';
import type { FieldErrors } from './api';
import { useApplication } from './context';
import { ActionForm, ErrorMessage, Field, useLoad } from './ui';
import { post, read } from './workspace-api';

export function LeaseDocument({ leaseId }: { leaseId: string }) {
  const [open, setOpen] = useState(false);
  return <details onToggle={event => setOpen(event.currentTarget.open)}>
    <summary>Signed lease PDF</summary>
    {open && <LeaseDocumentControls key={leaseId} leaseId={leaseId} />}
  </details>;
}

function LeaseDocumentControls({ leaseId }: { leaseId: string }) {
  const { api, revision, download } = useApplication();
  const path = `/leases/${leaseId}/document` as const;
  const [attempt, setAttempt] = useState(0);
  const [uploaded, setUploaded] = useState(false);
  const [uploadError, setUploadError] = useState<unknown>();
  const [downloadError, setDownloadError] = useState<unknown>();
  const uploadInstructions = useId();
  const uploadingResult = useRef<HTMLParagraphElement>(null);
  const downloading = useRef(false);
  const [busy, setBusy] = useState(false);
  const result = useLoad(() => read(api, `${path}/metadata`), [api, path, revision, attempt],
    ([previousApi, previousPath]) => previousApi === api && previousPath === path);
  const documentId = result.data?.documentId;
  useEffect(() => { if (uploaded) uploadingResult.current?.focus(); }, [uploaded]);

  async function save() {
    if (!documentId || downloading.current) return;
    downloading.current = true;
    setBusy(true);
    setDownloadError(undefined);
    try {
      await download(path, `lease-${documentId}.pdf`);
    } catch (error) {
      setDownloadError(error);
    } finally {
      downloading.current = false;
      setBusy(false);
    }
  }

  return <>
    {uploaded && <p ref={uploadingResult} tabIndex={-1} role="status">Signed lease PDF attached.</p>}
    <ErrorMessage error={uploadError} />
    {result.loading && <p role="status">Loading lease document...</p>}
    <ErrorMessage error={result.error} />
    {!!result.error && <button type="button" onClick={() => setAttempt(value => value + 1)}>Try again</button>}
    {result.data && (documentId ? <>
      <button type="button" disabled={busy} onClick={save}>{busy ? 'Downloading...' : 'Download signed PDF'}</button>
      <ErrorMessage error={downloadError} />
    </> : <>
      {!uploaded && <p>No signed PDF attached.</p>}
      {result.data.canUpload && !uploaded && <ActionForm title="Attach signed lease PDF" submit="Attach PDF"
        validate={(form): FieldErrors => {
          const file = form.get('file');
          return file instanceof File && file.size > 0 && file.size <= 2_097_152
            ? {} : { file: ['Choose a PDF document up to 2 MiB.'] };
        }}
        onSubmit={form => post(api, path, form)}
        onPendingChange={pending => { if (pending) setUploadError(undefined); }}
        onError={error => {
          setUploadError(error);
          setAttempt(value => value + 1);
        }}
        onSuccess={() => {
          setUploaded(true);
          setAttempt(value => value + 1);
        }}>
        <p id={uploadInstructions}>Use a synthetic, signed PDF only. Do not upload real leases or personal data. Attachments cannot be replaced.</p>
        <Field label="PDF document" errorKey="file">
          <input type="file" name="file" accept="application/pdf,.pdf" aria-describedby={uploadInstructions} required />
        </Field>
      </ActionForm>}
    </>)}
  </>;
}
