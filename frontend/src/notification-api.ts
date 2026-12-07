import type { Api, Notification, Page } from './types';

export const notificationApi = {
  list: (api: Api, page: number, pageSize: number) =>
    api<Page<Notification>>(`/notifications?${new URLSearchParams({ page: String(page), pageSize: String(pageSize) })}`),
  unreadCount: (api: Api) => api<{ count: number }>('/notifications/unread-count'),
  setRead: (api: Api, id: string, read: boolean) =>
    api<void>(`/notifications/${encodeURIComponent(id)}/${read ? 'read' : 'unread'}`, 'POST'),
  markAllRead: (api: Api) => api<void>('/notifications/read-all', 'POST'),
};

function cacheReads<T>() {
  const entries = new Map<string, { result: Promise<T>; expiresAt: number }>();
  return (key: string, load: () => Promise<T>): Promise<T> => {
    const cached = entries.get(key);
    if (cached && cached.expiresAt > Date.now()) return cached.result;

    const entry = {
      expiresAt: Infinity,
      result: load().then(data => {
        entry.expiresAt = Date.now() + 30_000;
        return data;
      }, error => {
        if (entries.get(key) === entry) entries.delete(key);
        throw error;
      }),
    };
    entries.delete(key);
    entries.set(key, entry);
    if (entries.size > 16) {
      const oldest = entries.keys().next();
      if (!oldest.done) entries.delete(oldest.value);
    }
    return entry.result;
  };
}

export function createNotificationCache() {
  let account: { id: string; list: ReturnType<typeof cacheReads<Page<Notification>>>;
    count: ReturnType<typeof cacheReads<{ count: number }>> } | undefined;
  function forAccount(id: string) {
    if (account?.id !== id) account = { id, list: cacheReads<Page<Notification>>(), count: cacheReads<{ count: number }>() };
    return account;
  }
  return {
    list: (api: Api, accountId: string, page: number, pageSize: number) =>
      forAccount(accountId).list(`${page}:${pageSize}`, () => notificationApi.list(api, page, pageSize)),
    unreadCount: (api: Api, accountId: string) =>
      forAccount(accountId).count('unread', () => notificationApi.unreadCount(api)),
    clear: () => { account = undefined; },
  };
}
