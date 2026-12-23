import React, { useEffect, useId, useRef } from 'react';

export function BillingDialog({ title, opener, onClose, busy = false, closeLabel = 'Close', wide = false, children }: {
  title: string; opener: React.RefObject<HTMLButtonElement | null>; onClose: () => void;
  busy?: boolean; closeLabel?: string; wide?: boolean; children: React.ReactNode;
}) {
  const dialog = useRef<HTMLDialogElement>(null);
  const titleId = useId();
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
  return <dialog ref={dialog} className={`contact-dialog billing-dialog${wide ? ' billing-dialog-wide' : ''}`}
    aria-labelledby={titleId} tabIndex={-1}
    onCancel={event => { event.preventDefault(); if (!busy) onClose(); }}
    onKeyDown={event => {
      if (event.key !== 'Tab') return;
      const controls = Array.from(event.currentTarget.querySelectorAll<HTMLElement>(
        'button, input, select, textarea, a[href], summary, [tabindex]',
      )).filter(control => control.tabIndex >= 0 && !control.matches(':disabled') && control.getClientRects().length > 0);
      const first = controls[0], last = controls.at(-1);
      if (!first) { event.preventDefault(); event.currentTarget.focus(); }
      else if (event.shiftKey && (document.activeElement === first || document.activeElement === event.currentTarget)) {
        event.preventDefault(); last?.focus();
      } else if (!event.shiftKey && document.activeElement === last) {
        event.preventDefault(); first.focus();
      }
    }}>
    <div className="section-heading billing-dialog-heading">
      <h2 id={titleId}>{title}</h2>
      <button type="button" disabled={busy} onClick={onClose}>{closeLabel}</button>
    </div>
    {children}
  </dialog>;
}
