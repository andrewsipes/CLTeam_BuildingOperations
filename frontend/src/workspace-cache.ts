import type { Api } from './types';

export function createWorkspaceCache() {
  type Entry = { result: Promise<unknown>; expiresAt: number };
  const entries = new Map<string, Entry>();
  let activeScope: string | undefined;
  const clear = () => entries.clear();

  function activate(scope: string | undefined) {
    if (activeScope !== scope) {
      clear();
      activeScope = scope;
    }
  }

  function forScope(scope: string, transport: Api): Api {
    return async <T>(path: string, method = 'GET', body?: unknown): Promise<T> => {
      if (activeScope !== scope) return transport<T>(path, method, body);
      // Identity, sensitive roster reads, and availability must not reuse a cached response.
      if (method === 'GET' && (/^\/me(?:\/profile)?(?:\?|$)/.test(path) ||
        /^\/leases\/[^/]+\/document\/metadata$/.test(path) ||
        /^\/buildings\/[^/]+\/units\/[^/]+\/(?:availability$|occupancy-history(?:\?|$))/.test(path)))
        return transport<T>(path);
      if (method !== 'GET') {
        const result = await transport<T>(path, method, body);
        if (activeScope === scope) clear();
        return result;
      }

      const cached = entries.get(path);
      // The typed workspace client assigns exactly one response type to each GET URL.
      if (cached && cached.expiresAt > Date.now()) return cached.result as Promise<T>;
      const result = transport<T>(path);
      const entry = { result, expiresAt: Infinity };
      entries.delete(path);
      entries.set(path, entry);
      if (entries.size > 64) {
        const oldest = entries.keys().next();
        if (!oldest.done) entries.delete(oldest.value);
      }
      try {
        const data = await result;
        entry.expiresAt = Date.now() + 30_000;
        return data;
      } catch (error) {
        if (entries.get(path) === entry) entries.delete(path);
        throw error;
      }
    };
  }

  return { activate, forScope, clear };
}
