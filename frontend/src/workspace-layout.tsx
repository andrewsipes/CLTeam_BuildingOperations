'use client';

import { createContext, useState, type ReactNode } from 'react';

export const WorkspaceLayoutContext = createContext<{
  unreadCount: number;
  setUnreadCount: (count: number) => void;
} | null>(null);

export function WorkspaceLayout({ children }: { children: ReactNode }) {
  const [unreadCount, setUnreadCount] = useState(0);
  return <WorkspaceLayoutContext.Provider value={{ unreadCount, setUnreadCount }}>
    {children}
  </WorkspaceLayoutContext.Provider>;
}
