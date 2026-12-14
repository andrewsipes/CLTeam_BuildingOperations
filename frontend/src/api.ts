export type FieldErrors = Readonly<Record<string, readonly string[]>>;

export class ApiError extends Error {
  constructor(public status: number, message: string, public traceId?: string, public fieldErrors?: FieldErrors) {
    super(message);
    this.name = 'ApiError';
  }
}

function validationErrors(value: unknown): FieldErrors | undefined {
  if (!value || typeof value !== 'object' || Array.isArray(value)) return;
  const entries = Object.entries(value).flatMap(([key, messages]) =>
    Array.isArray(messages) && messages.every(message => typeof message === 'string') && messages.length
      ? [[key, messages] as const] : []);
  return entries.length ? Object.fromEntries(entries) : undefined;
}

let csrf: Promise<string> | undefined;
let expiryTimer: ReturnType<typeof setTimeout> | undefined;
export function clearSessionExpiry() {
  if (expiryTimer) clearTimeout(expiryTimer);
  expiryTimer = undefined;
}
function expireSession() {
  clearSessionExpiry(); resetCsrfToken();
  window.dispatchEvent(new Event('buildingops:session-expired'));
}
function observeSession(response: Response, path: string) {
  if (response.status === 401 && path !== '/auth/login') { expireSession(); return; }
  const expiry = response.headers?.get('X-Session-Expires-At');
  if (!expiry) return;
  const deadline = Date.parse(expiry);
  if (!Number.isFinite(deadline)) throw new Error('The server returned an invalid session expiration.');
  clearSessionExpiry();
  expiryTimer = setTimeout(expireSession, Math.max(0, deadline - Date.now()));
}
export function resetCsrfToken(): void { csrf = undefined; }
async function csrfToken(): Promise<string> {
  if (!csrf) csrf = fetch('/api/v1/auth/csrf', { cache: 'no-store', credentials: 'same-origin' })
    .then(async response => {
      if (!response.ok) throw new ApiError(response.status, 'Cannot initialize the local sign-in session. Refresh and retry.');
      const value = await response.json();
      if (!value.token) throw new Error('The server did not return a CSRF token.');
      return value.token as string;
    }).catch(error => { csrf = undefined; throw error; });
  return csrf;
}

export async function request<T>(path: string, method = 'GET', body?: unknown): Promise<T> {
  const form = body instanceof FormData;
  const protection = !['GET', 'HEAD', 'OPTIONS'].includes(method) ? await csrfToken() : undefined;
  const response = await fetch(`/api/v1${path}`, {
    method,
    credentials: 'same-origin',
    headers: {
      ...(protection ? { 'X-CSRF-TOKEN': protection } : {}),
      ...(body !== undefined && !form ? { 'Content-Type': 'application/json' } : {}),
    },
    body: body === undefined ? undefined : form ? body : JSON.stringify(body),
    cache: 'no-store',
  });
  observeSession(response, path);
  if (!response.ok) {
    const text = await response.text();
    let detail = `Request failed (${response.status}).`;
    let traceId = response.headers.get('X-Correlation-ID') || undefined;
    let fieldErrors: FieldErrors | undefined;
    if (response.headers.get('content-type')?.includes('json')) {
      try {
        const problem = JSON.parse(text);
        fieldErrors = validationErrors(problem.errors);
        const errors = fieldErrors ? Object.values(fieldErrors).flat().join(' ') : '';
        detail = problem.detail || errors || problem.title || detail;
        traceId = problem.traceId || traceId;
      } catch {
        detail = `The server returned an unreadable error (${response.status}).`;
      }
    }
    throw new ApiError(response.status, detail, traceId, fieldErrors);
  }
  if (response.status === 204) return undefined as T;
  return response.json();
}

export async function download(path: string, name: string): Promise<void> {
  const response = await fetch(`/api/v1${path}`, { credentials: 'same-origin',
    cache: 'no-store' });
  observeSession(response, path);
  if (!response.ok) throw new ApiError(response.status, `Download failed (${response.status}).`);
  const url = URL.createObjectURL(await response.blob());
  const link = document.createElement('a');
  link.href = url;
  link.download = name;
  document.body.appendChild(link);
  link.click();
  link.remove();
  URL.revokeObjectURL(url);
}
