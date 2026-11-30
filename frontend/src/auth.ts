import { InteractionRequiredAuthError, PublicClientApplication } from '@azure/msal-browser';
import { RuntimeConfig } from './types';
import { request, resetCsrfToken } from './api';

const guid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

export function validateConfig(value: RuntimeConfig): void {
  if (value?.mode === 'Local') return;
  if (!value || !guid.test(value.tenantId) || !guid.test(value.clientId) ||
      !/^api:\/\/[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}\/access_as_user$/i.test(value.apiScope)) {
    throw new Error('Deployment configuration is missing. Set ENTRA_TENANT_ID, ENTRA_SPA_CLIENT_ID, and ENTRA_API_CLIENT_ID, then redeploy.');
  }
}

let startup: { key: string; promise: Promise<Auth> } | undefined;
export function initializeAuth(config: RuntimeConfig): Promise<Auth> {
  validateConfig(config);
  const key = JSON.stringify(config);
  if (startup) {
    if (startup.key !== key) throw new Error('Sign-in configuration changed. Reload the page.');
    return startup.promise;
  }
  const promise = (config.mode === 'Local' ? createLocalAuth() : createAuth(config))
    .catch(error => { startup = undefined; throw error; });
  startup = { key, promise };
  return promise;
}

async function createAuth(config: RuntimeConfig) {
  const client = new PublicClientApplication({
    auth: {
      clientId: config.clientId,
      authority: `https://login.microsoftonline.com/${config.tenantId}`,
      redirectUri: window.location.origin,
      postLogoutRedirectUri: window.location.origin,
    },
    cache: { cacheLocation: 'sessionStorage' },
  });
  await client.initialize();
  const result = await client.handleRedirectPromise();
  const accounts = client.getAllAccounts();
  if (result?.account) client.setActiveAccount(result.account);
  else if (accounts.length === 1) client.setActiveAccount(accounts[0]);
  return {
    signedIn: !!client.getActiveAccount(),
    name: client.getActiveAccount()?.name || 'Signed-in user',
    signIn: () => client.loginRedirect({ scopes: [config.apiScope], prompt: 'select_account' }),
    signOut: () => client.logoutRedirect(),
    token: async () => {
      const account = client.getActiveAccount();
      if (!account) throw new Error('Sign in before using the application.');
      try {
        return (await client.acquireTokenSilent({ account, scopes: [config.apiScope] })).accessToken;
      } catch (error) {
        if (error instanceof InteractionRequiredAuthError) {
          await client.acquireTokenRedirect({ account, scopes: [config.apiScope] });
          throw new Error('Redirecting to Microsoft sign-in.');
        }
        throw error;
      }
    },
  };
}
async function createLocalAuth(): Promise<Auth> {
  const session = await request<{ signedIn: boolean; name: string }>('', '/auth/session');
  const value: Auth = {
    mode: 'Local', signedIn: session.signedIn, name: session.name,
    signIn: async (userName, password) => {
      const result = await request<{ name: string }>('', '/auth/login', 'POST', { userName, password });
      resetCsrfToken();
      return result;
    },
    signOut: async () => {
      await request('', '/auth/logout', 'POST');
      resetCsrfToken();
    },
    token: async () => '',
  };
  return value;
}
export interface Auth {
  mode?: 'Local'; signedIn: boolean; name: string;
  signIn(userName?: string, password?: string): Promise<void | { name: string }>;
  signOut(): Promise<void>;
  token(): Promise<string>;
}
