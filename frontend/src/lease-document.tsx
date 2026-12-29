import React, { useEffect, useRef, useState } from 'react';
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
  const [downloadError, setDownloadError] = useState<unknown>();
  const uploadingResult = useRef<HTMLParagraphElement>(null);
  const downloading = useRef(false);
  const [busy, setBusy] = useState(false);
  const result = useLoad(() => read(api, `${path}/metadata`), [api, path, revision, attempt]);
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
    {result.loading && <p role="status">Loading lease document...</p>}
    <ErrorMessage error={result.error} />
    {!!result.error && <button type="button" onClick={() => setAttempt(value => value + 1)}>Try again</button>}
    {result.data && (documentId ? <>
      <button type="button" disabled={busy} onClick={save}>{busy ? 'Downloading...' : 'Download signed PDF'}</button>
      <ErrorMessage error={downloadError} />
    </> : <>
      <p>No signed PDF attached.</p>
      {result.data.canUpload && <ActionForm title="Attach signed lease PDF" submit="Attach PDF" onSubmit={async form => {
        const file = form.get('file');
        if (!(file instanceof File) || file.size < 1 || file.size > 2_097_152)
          throw new Error('Choose a PDF document up to 2 MiB.');
        await post(api, path, form);
      }} onSuccess={() => {
        setUploaded(true);
        setAttempt(value => value + 1);
      }}>
        <p>Choose an already-signed PDF. Attachments cannot be replaced in this app.</p>
        <Field label="PDF document" errorKey="file"><input type="file" name="file" accept="application/pdf,.pdf" required /></Field>
      </ActionForm>}
    </>)}
  </>;
}
