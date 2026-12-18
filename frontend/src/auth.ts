import { post, read } from './workspace-api';
import { RuntimeConfig } from './types';
import { request, resetCsrfToken, clearSessionExpiry } from './api';

export function validateConfig(value: RuntimeConfig): void {
  if (!value || !['Local', 'Entra'].includes(value.mode))
    throw new Error('Deployment configuration must select Local or Entra cookie authentication.');
}
let startup: { key: string; promise: Promise<Auth> } | undefined;
export function openSessionChangeChannel(): BroadcastChannel | undefined {
  if (typeof BroadcastChannel !== 'undefined') return new BroadcastChannel('buildingops:session-change');
}

function notifySessionChange() {
  const channel = openSessionChangeChannel();
  channel?.postMessage(null);
  channel?.close();
}

export function initializeAuth(config: RuntimeConfig): Promise<Auth> {
  validateConfig(config);
  const key = JSON.stringify(config);
  if (startup) {
    if (startup.key !== key) throw new Error('Sign-in configuration changed. Reload the page.');
    return startup.promise;
  }
  const promise = createAuth(config).catch(error => { startup = undefined; throw error; });
  startup = { key, promise };
  return promise;
}
async function createAuth(config: RuntimeConfig): Promise<Auth> {
  const session = await read(request, '/auth/session');
  if (config.mode === 'Entra' && session.signedIn) notifySessionChange();
  return {
    mode: config.mode, signedIn: session.signedIn, name: session.name,
    signIn: async (userName, password, returnQuery) => {
      if (config.mode === 'Entra') {
        // The backend OAuth challenge requires full document navigation, not a Next page transition.
        // eslint-disable-next-line @next/next/no-location-assign-relative-destination
        window.location.assign(`/api/v1/auth/microsoft${returnQuery?.size ? `?${returnQuery}` : ''}`);
        return;
      }
      if (!userName || !password) throw new Error('Username and password are required.');
      const result = await post(request, '/auth/login', { userName, password });
      resetCsrfToken();
      notifySessionChange();
      return result;
    },
    signOut: async () => {
      await post(request, '/auth/logout');
      resetCsrfToken(); clearSessionExpiry();
      notifySessionChange();
    },
  };
}
export interface Auth {
  mode?: 'Local' | 'Entra'; signedIn: boolean; name: string;
  signIn(userName?: string, password?: string, returnQuery?: URLSearchParams): Promise<void | { name: string }>;
  signOut(): Promise<void>;
}
