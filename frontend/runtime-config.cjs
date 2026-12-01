const guid = /^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i;

function environmentConfig(env) {
  if (env.AUTH_MODE === 'Local') return { mode: 'Local', tenantId: '', clientId: '', apiScope: '' };
  if (env.AUTH_MODE && env.AUTH_MODE !== 'Entra') throw new Error('AUTH_MODE must be Local or Entra.');
  if (![env.ENTRA_TENANT_ID, env.ENTRA_SPA_CLIENT_ID, env.ENTRA_API_CLIENT_ID].every(value => guid.test(value || '')))
    throw new Error('Set ENTRA_TENANT_ID, ENTRA_SPA_CLIENT_ID, and ENTRA_API_CLIENT_ID to application registration GUIDs.');
  return { tenantId: env.ENTRA_TENANT_ID, clientId: env.ENTRA_SPA_CLIENT_ID,
    apiScope: `api://${env.ENTRA_API_CLIENT_ID}/access_as_user` };
}

module.exports = { environmentConfig };
