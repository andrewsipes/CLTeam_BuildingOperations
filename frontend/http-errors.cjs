const { randomUUID } = require('node:crypto');
const { STATUS_CODES } = require('node:http');

const networkCodes = new Set([
  'ECONNREFUSED', 'ECONNRESET', 'ENOTFOUND', 'EAI_AGAIN', 'ETIMEDOUT', 'EPIPE',
  'ABORT_ERR', 'UND_ERR_CONNECT_TIMEOUT', 'UND_ERR_HEADERS_TIMEOUT', 'UND_ERR_BODY_TIMEOUT', 'UND_ERR_SOCKET',
]);

/** @param {number} status @param {string} detail */
function createProblem(status, detail) {
  const traceId = randomUUID();
  return {
    body: { type: 'about:blank', title: STATUS_CODES[status], status, detail, traceId },
    headers: {
      'Content-Type': 'application/problem+json',
      'Cache-Control': 'no-store',
      'X-Correlation-ID': traceId,
    },
  };
}

/** @param {unknown} error */
function networkCode(error) {
  if (typeof error !== 'object' || error === null || !('code' in error)) return undefined;
  return typeof error.code === 'string' && networkCodes.has(error.code) ? error.code : undefined;
}

/**
 * @param {'api' | 'frontend' | 'configuration'} boundary
 * @param {unknown} error
 * @param {string | undefined} traceId
 */
function logFailure(boundary, error, traceId) {
  const cause = typeof error === 'object' && error !== null && 'cause' in error ? error.cause : undefined;
  // Error messages, arbitrary codes and nested exception objects can contain credentials.
  console.error('Frontend request failed', {
    boundary, traceId,
    errorType: error instanceof TypeError ? 'TypeError' : error instanceof Error ? 'Error' : 'Unknown',
    code: networkCode(error) || networkCode(cause) || 'unclassified',
  });
}

module.exports = { createProblem, logFailure };
