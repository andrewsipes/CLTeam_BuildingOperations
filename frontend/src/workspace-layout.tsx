'use client';

import { createContext, useCallback, useState, type ReactNode } from 'react';
import { createWorkspaceCache } from './workspace-cache';

type UnreadBadge = { accountId: string; count: number };
export const WorkspaceLayoutContext = createContext<{
  badge?: UnreadBadge;
  setBadge: (badge: UnreadBadge) => void;
  cache: ReturnType<typeof createWorkspaceCache>;
  clearSessionData: () => void;
} | null>(null);

export function WorkspaceLayout({ children }: { children: ReactNode }) {
  const [badge, setBadge] = useState<UnreadBadge>();
  const [cache] = useState(createWorkspaceCache);
  const clearSessionData = useCallback(() => {
    cache.activate(undefined);
    setBadge(undefined);
  }, [cache]);
  return <WorkspaceLayoutContext.Provider value={{ badge, setBadge, cache, clearSessionData }}>
    {children}
  </WorkspaceLayoutContext.Provider>;
}
