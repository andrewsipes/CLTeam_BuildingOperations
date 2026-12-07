'use client';

import { createContext, useCallback, useState, type ReactNode } from 'react';
import { createNotificationCache } from './notification-api';

type UnreadBadge = { accountId: string; count: number };
export const WorkspaceLayoutContext = createContext<{
  badge?: UnreadBadge;
  setBadge: (badge: UnreadBadge) => void;
  notifications: ReturnType<typeof createNotificationCache>;
  clearSessionData: () => void;
} | null>(null);

export function WorkspaceLayout({ children }: { children: ReactNode }) {
  const [badge, setBadge] = useState<UnreadBadge>();
  const [notifications] = useState(createNotificationCache);
  const clearSessionData = useCallback(() => {
    notifications.clear();
    setBadge(undefined);
  }, [notifications]);
  return <WorkspaceLayoutContext.Provider value={{ badge, setBadge, notifications, clearSessionData }}>
    {children}
  </WorkspaceLayoutContext.Provider>;
}
