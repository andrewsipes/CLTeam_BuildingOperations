import Link from 'next/link';

export function RouteStatus({ status, message, retry }: {
  status: 403 | 404 | 500; message?: string; retry?: () => void;
}) {
  const [title, detail] = {
    403: ['Access denied', 'Your role does not have access to this page.'],
    404: ['Page not found', 'The requested page or record is unavailable.'],
    500: ['Something went wrong', 'Try again, or return to the overview.'],
  }[status];
  return <section className="card">
    <h1>{status} — {title}</h1>
    <p role={status === 404 ? undefined : 'alert'}>{message ?? detail}</p>
    {retry && <button type="button" onClick={retry}>Try again</button>}
    <Link href="/dashboard">Return to overview</Link>
  </section>;
}
