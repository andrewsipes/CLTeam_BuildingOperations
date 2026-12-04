function environmentConfig(env) {
  if (env.AUTH_MODE === 'Local') return { mode: 'Local' };
  if (env.AUTH_MODE && env.AUTH_MODE !== 'Entra') throw new Error('AUTH_MODE must be Local or Entra.');
  return { mode: 'Entra' };
}

module.exports = { environmentConfig };
