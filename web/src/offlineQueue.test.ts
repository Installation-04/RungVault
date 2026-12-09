// @vitest-environment jsdom
import { expect, it } from 'vitest';
import { HttpError } from './api';
import { flush, isNetworkError, type QueuedPhoto, type QueueStore } from './offlineQueue';

function memory(items: QueuedPhoto[]): QueueStore {
  const m = [...items];
  return { add: async (p) => { m.push(p); }, all: async () => [...m].sort((a, b) => a.at - b.at), remove: async (id) => { m.splice(m.findIndex((x) => x.id === id), 1); } };
}
const photo = (id: string, at: number): QueuedPhoto => ({ id, equipmentId: 'e', name: `${id}.jpg`, blob: new Blob(['x']), at });

it('sends the waiting photos in order and empties the queue', async () => {
  const store = memory([photo('b', 2), photo('a', 1)]);
  const order: string[] = [];
  const r = await flush(store, async (p) => { order.push(p.id); });
  expect(order).toEqual(['a', 'b']);
  expect(r).toEqual({ sent: 2, dropped: 0, left: 0 });
});

it('stops at the first network problem and keeps everything not yet sent', async () => {
  const store = memory([photo('a', 1), photo('b', 2), photo('c', 3)]);
  let n = 0;
  const r = await flush(store, async () => { if (++n === 2) throw new TypeError('Failed to fetch'); });
  expect(r).toEqual({ sent: 1, dropped: 0, left: 2 });
});

it('drops a photo the server refuses for good, but keeps it when the person is signed out or the server is down', async () => {
  const refuse = memory([photo('a', 1), photo('b', 2)]);
  expect(await flush(refuse, async (p) => { if (p.id === 'a') throw new HttpError(404, 'no'); })).toEqual({ sent: 1, dropped: 1, left: 0 });
  const signedOut = memory([photo('a', 1)]);
  expect(await flush(signedOut, async () => { throw new HttpError(401, 'no'); })).toEqual({ sent: 0, dropped: 0, left: 1 });
  const down = memory([photo('a', 1)]);
  expect(await flush(down, async () => { throw new HttpError(503, 'down'); })).toEqual({ sent: 0, dropped: 0, left: 1 });
});

it('tells a missing network from a server answer', () => {
  expect(isNetworkError(new TypeError('Failed to fetch'))).toBe(true);
  expect(isNetworkError(new HttpError(500, 'x'))).toBe(false);
});
