export class ApiError extends Error {
  constructor(public status: number, message: string, public traceId?: string) {
    super(message);
    this.name = 'ApiError';
  }
}
let csrf: Promise<string> | undefined;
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

export async function request<T>(token: string, path: string, method = 'GET', body?: unknown): Promise<T> {
  const form = body instanceof FormData;
  const protection = !token && !['GET', 'HEAD', 'OPTIONS'].includes(method) ? await csrfToken() : undefined;
  const response = await fetch(`/api/v1${path}`, {
    method,
    credentials: 'same-origin',
    headers: {
      ...(token ? { Authorization: `Bearer ${token}` } : {}),
      ...(protection ? { 'X-CSRF-TOKEN': protection } : {}),
      ...(body !== undefined && !form ? { 'Content-Type': 'application/json' } : {}),
    },
    body: body === undefined ? undefined : form ? body : JSON.stringify(body),
    cache: 'no-store',
  });
  if (!response.ok) {
    const text = await response.text();
    let detail = `Request failed (${response.status}).`;
    let traceId = response.headers.get('X-Correlation-ID') || undefined;
    if (response.headers.get('content-type')?.includes('json')) {
      try {
        const problem = JSON.parse(text);
        const errors = problem.errors ? Object.values(problem.errors).flat().join(' ') : '';
        detail = problem.detail || errors || problem.title || detail;
        traceId = problem.traceId || traceId;
      } catch {
        detail = `The server returned an unreadable error (${response.status}).`;
      }
    }
    throw new ApiError(response.status, detail, traceId);
  }
  if (response.status === 204) return undefined as T;
  return response.json();
}

export async function download(token: string, path: string, name: string): Promise<void> {
  const response = await fetch(`/api/v1${path}`, { credentials: 'same-origin',
    headers: token ? { Authorization: `Bearer ${token}` } : {}, cache: 'no-store' });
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
