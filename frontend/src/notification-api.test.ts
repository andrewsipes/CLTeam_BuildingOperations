import { request } from './api';
import { createNotificationCache } from './notification-api';

test('shares pending reads, keys pages separately, and reloads stale data', async () => {
  vi.useFakeTimers({ toFake: ['Date'] });
  try {
    const pending = Promise.withResolvers<Response>();
    const page = { items: [], total: 0, page: 1, pageSize: 25 };
    const fetchMock = vi.fn().mockReturnValueOnce(pending.promise)
      .mockImplementation(async () => Response.json(page));
    vi.stubGlobal('fetch', fetchMock);
    const cache = createNotificationCache();
    const first = cache.list(request, 'account', 1, 25);
    expect(cache.list(request, 'account', 1, 25)).toBe(first);
    await cache.list(request, 'account', 2, 25);
    await cache.list(request, 'account', 1, 3);
    pending.resolve(Response.json(page));
    await first;
    vi.setSystemTime(Date.now() + 29_999);
    expect(cache.list(request, 'account', 1, 25)).toBe(first);
    vi.setSystemTime(Date.now() + 1);
    await cache.list(request, 'account', 1, 25);
    expect(fetchMock.mock.calls.map(([path]) => path)).toEqual([
      '/api/v1/notifications?page=1&pageSize=25',
      '/api/v1/notifications?page=2&pageSize=25',
      '/api/v1/notifications?page=1&pageSize=3',
      '/api/v1/notifications?page=1&pageSize=25',
    ]);
  } finally {
    vi.useRealTimers();
    vi.unstubAllGlobals();
  }
});
