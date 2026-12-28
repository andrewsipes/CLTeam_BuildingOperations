import { request } from './api';
import { expectTypeOf } from 'vitest';
import { post, read, readPage, type ReadResult } from './workspace-api';
import { createWorkspaceCache } from './workspace-cache';
import type { Page, TextEntry, WorkDetail, WorkStatus } from './types';

afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

test('the client binds detail and nested list routes to distinct responses and types mutation bodies', () => {
  expectTypeOf<ReadResult<`/work-orders/${string}`>>().toExtend<WorkDetail>();
  expectTypeOf<ReadResult<`/work-orders/${string}/internal-notes?pageSize=100`>>().toEqualTypeOf<Page<TextEntry>>();
  expectTypeOf<Parameters<typeof post<`/work-orders/${string}/comments`>>[2]>().toEqualTypeOf<{ text: string }>();
  expectTypeOf<Parameters<typeof post<`/work-orders/${string}/transitions`>>[2]>().toEqualTypeOf<{ status: WorkStatus; version: string }>();
});

test('coalesces reads, separates scopes and pages, and reloads after expiry', async () => {
  vi.useFakeTimers({ toFake: ['Date'] });
  const pending = Promise.withResolvers<Response>();
  const page = { items: [], total: 0, page: 1, pageSize: 25 };
  const fetchMock = vi.fn().mockReturnValueOnce(pending.promise)
    .mockImplementation(async () => Response.json(page));
  vi.stubGlobal('fetch', fetchMock);
  const cache = createWorkspaceCache();
  cache.activate('account');
  const api = cache.forScope('account', request);
  const first = readPage(api, '/work-orders?buildingId=one', 1, 25);
  const duplicate = readPage(api, '/work-orders?buildingId=one', 1, 25);
  await readPage(api, '/work-orders?buildingId=one', 2, 25);
  await readPage(api, '/work-orders?buildingId=two', 1, 25);
  pending.resolve(Response.json(page));
  expect(await duplicate).toBe(await first);
  vi.setSystemTime(Date.now() + 29_999);
  await readPage(api, '/work-orders?buildingId=one', 1, 25);
  vi.setSystemTime(Date.now() + 1);
  await readPage(api, '/work-orders?buildingId=one', 1, 25);
  expect(fetchMock.mock.calls.map(([path]) => path)).toEqual([
    '/api/v1/work-orders?buildingId=one&page=1&pageSize=25',
    '/api/v1/work-orders?buildingId=one&page=2&pageSize=25',
    '/api/v1/work-orders?buildingId=two&page=1&pageSize=25',
    '/api/v1/work-orders?buildingId=one&page=1&pageSize=25',
  ]);
});

test('only successful writes invalidate cached data and pre-write responses cannot repopulate it', async () => {
  const pending = Promise.withResolvers<Response>();
  const fetchMock = vi.fn().mockReturnValueOnce(pending.promise)
    .mockImplementation(async (path, init) => {
      if (path.endsWith('/auth/csrf')) return Response.json({ token: 'test' });
      if (init.method === 'POST') return path.endsWith('/read-all')
        ? Response.json({ title: 'Write failed' }, { status: 409 })
        : new Response(null, { status: 204 });
      return Response.json({ count: 2 });
    });

  vi.stubGlobal('fetch', fetchMock);
  const cache = createWorkspaceCache();
  cache.activate('account');
  const api = cache.forScope('account', request);
  const before = read(api, '/notifications/unread-count');
  await expect(post(api, '/notifications/read-all')).rejects.toThrow('Write failed');
  const sameRead = read(api, '/notifications/unread-count');
  expect(fetchMock.mock.calls.filter(([path]) => path.endsWith('unread-count'))).toHaveLength(1);
  await post(api, '/notifications/notice/read');
  expect(await read(api, '/notifications/unread-count')).toEqual({ count: 2 });
  pending.resolve(Response.json({ count: 1 }));
  await Promise.all([before, sameRead]);
  expect(await read(api, '/notifications/unread-count')).toEqual({ count: 2 });
  expect(fetchMock.mock.calls.filter(([path]) => path.endsWith('unread-count'))).toHaveLength(2);
});

test('reads workspace identity and contact details fresh instead of caching them', async () => {
  const first = { displayName: 'Synthetic resident', email: 'before@example.invalid', phone: '+1 202-555-0101' };
  const second = { ...first, email: 'after@example.invalid' };
  vi.stubGlobal('fetch', vi.fn()
    .mockResolvedValueOnce(Response.json({ id: 'before' }))
    .mockResolvedValueOnce(Response.json(first))
    .mockResolvedValueOnce(Response.json({ id: 'after' }))
    .mockResolvedValueOnce(Response.json(second)));
  const cache = createWorkspaceCache();
  cache.activate('resident');
  const api = cache.forScope('resident', request);
  expect((await read(api, '/me')).id).toBe('before');
  expect(await read(api, '/me/profile')).toEqual(first);
  expect((await read(api, '/me')).id).toBe('after');
  expect(await read(api, '/me/profile')).toEqual(second);
});

test('dated unit roster reads always reach the current session and authorization check', async () => {
  const load = vi.fn().mockImplementation(async () => Response.json({ items: [], total: 0 }));
  vi.stubGlobal('fetch', load);
  const cache = createWorkspaceCache();
  cache.activate('manager:building');
  const api = cache.forScope('manager:building', request);
  const path = '/buildings/building/units/unit/occupancy-history?on=2026-03-01';
  await read(api, path);
  await read(api, path);
  expect(load).toHaveBeenCalledTimes(2);
});

test('a late request from a replaced permission scope does not restore its cache', async () => {
  const load = vi.fn().mockImplementation(async () => Response.json({ count: 1 }));
  vi.stubGlobal('fetch', load);
  const cache = createWorkspaceCache();
  const first = cache.forScope('resident:building', request);
  const second = cache.forScope('resident:removed-building', request);
  cache.activate('resident:building');
  await read(first, '/notifications/unread-count');
  cache.activate('resident:removed-building');
  await read(second, '/notifications/unread-count');
  await read(first, '/notifications/unread-count');
  await read(second, '/notifications/unread-count');
  expect(load).toHaveBeenCalledTimes(3);
  cache.activate('resident:building');
  await read(first, '/notifications/unread-count');
  expect(load).toHaveBeenCalledTimes(4);
});
