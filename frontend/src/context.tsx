import { createContext, useContext } from 'react';
import { Api, Building, Profile, Role } from './types';
import { readPage, type DownloadPath, type PagedPath, type PageItem } from './workspace-api';

export async function all<P extends PagedPath>(api: Api, path: P): Promise<PageItem<P>[]> {
  const items: PageItem<P>[] = [];
  let page = 1;
  while (true) {
    const result = await readPage(api, path, page++, 100);
    items.push(...result.items);
    if (items.length >= result.total || result.items.length === 0) return items;
  }
}
export const permits = (profile: Profile, role: Role, buildingId?: string) =>
  profile.roles.some(r => r.role === role && (role === 'Administrator' || !buildingId || r.buildingId === buildingId));

export const readsBuilding = (profile: Profile, buildingId?: string) =>
  permits(profile, 'Administrator') || permits(profile, 'BuildingManager', buildingId);

export function canVisit(profile: Profile, page: string, buildingId: string) {
  switch (page) {
    case 'properties': return readsBuilding(profile, buildingId);
    case 'map': return readsBuilding(profile, buildingId) || permits(profile, 'Resident', buildingId) ||
      permits(profile, 'Technician', buildingId);
    case 'administration': return permits(profile, 'Administrator');
    case 'settings': return readsBuilding(profile);
    case 'audit': return readsBuilding(profile, buildingId);
    case 'residents':
    case 'billing': return readsBuilding(profile, buildingId) || permits(profile, 'Resident', buildingId);
    default: return true;
  }
}

interface ApplicationContext {
  api: Api; profile: Profile; buildings: Building[]; buildingId: string; revision: number;
  unreadCount: number; refresh: () => void; download: (path: DownloadPath, name: string) => Promise<void>;
}
export const Application = createContext<ApplicationContext | null>(null);
export function useApplication() {
  const context = useContext(Application);
  if (!context) throw new Error('Application context is missing.');
  return context;
}
