import { PublicClientApplication } from '@azure/msal-browser';
import { initializeAuth, validateConfig } from './auth';

const mockAccount = { homeAccountId: 'synthetic-account', name: 'Synthetic resident' };
const mockClient = {
  initialize: jest.fn().mockResolvedValue(undefined), handleRedirectPromise: jest.fn().mockResolvedValue(null),
  getAllAccounts: () => [mockAccount], getActiveAccount: () => mockAccount, setActiveAccount: jest.fn(),
  acquireTokenSilent: jest.fn().mockResolvedValue({ accessToken: 'api-access-token' }),
};
jest.mock('@azure/msal-browser', () => ({ PublicClientApplication: jest.fn(() => mockClient), InteractionRequiredAuthError: class extends Error {} }));
const config = { tenantId: '20000000-0000-0000-0000-000000000001',
  clientId: '20000000-0000-0000-0000-000000000002', apiScope: 'api://20000000-0000-0000-0000-000000000003/access_as_user' };
beforeEach(() => {
  (PublicClientApplication as jest.Mock).mockImplementation(() => mockClient);
  mockClient.initialize.mockResolvedValue(undefined);
  mockClient.handleRedirectPromise.mockResolvedValue(null);
  mockClient.acquireTokenSilent.mockResolvedValue({ accessToken: 'api-access-token' });
});
test('rejects configuration that cannot request this application delegated scope', () => {
  expect(() => validateConfig({ ...config, tenantId: 'common' })).toThrow('Deployment configuration');
  expect(() => validateConfig({ ...config, apiScope: 'User.Read' })).toThrow('Deployment configuration');
});
test('initializes MSAL once during concurrent React effects and requests the API access token', async () => {
  const first = initializeAuth(config);
  expect(initializeAuth(config)).toBe(first);
  const auth = await first;
  expect(PublicClientApplication).toHaveBeenCalledTimes(1);
  expect(mockClient.initialize).toHaveBeenCalledTimes(1);
  expect(await auth.token()).toBe('api-access-token');
  expect(mockClient.acquireTokenSilent).toHaveBeenCalledWith({ account: mockAccount, scopes: [config.apiScope] });
});
