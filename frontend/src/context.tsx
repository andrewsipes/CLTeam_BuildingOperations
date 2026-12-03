import { createContext, useContext } from 'react';
import { Api, Building, Page, Profile, Role } from './types';

export async function all<T>(api: Api, path: string): Promise<T[]> {
  const items: T[] = [];
  let page = 1;
  while (true) {
    const result = await api<Page<T>>(`${path}${path.includes('?') ? '&' : '?'}page=${page++}&pageSize=100`);
    items.push(...result.items);
    if (items.length >= result.total || result.items.length === 0) return items;
  }
}
export const permits = (profile: Profile, role: Role, buildingId?: string) =>
  profile.roles.some(r => r.role === 'Administrator' || (r.role === role && (!buildingId || r.buildingId === buildingId)));

interface ApplicationContext {
  api: Api; profile: Profile; buildings: Building[]; buildingId: string; revision: number;
  unreadCount: number; refresh: () => void; download: (path: string, name: string) => Promise<void>;
}
export const Application = createContext<ApplicationContext | null>(null);
export function useApplication() {
  const context = useContext(Application);
  if (!context) throw new Error('Application context is missing.');
  return context;
}
