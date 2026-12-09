import { HttpError, api, newId } from './api';

/** A photo taken where there is no network: kept in the browser (IndexedDB) and sent once the server answers again. */
export interface QueuedPhoto { id: string; equipmentId: string; versionId?: string; name: string; blob: Blob; at: number }

export interface QueueStore {
  add(p: QueuedPhoto): Promise<void>;
  all(): Promise<QueuedPhoto[]>;
  remove(id: string): Promise<void>;
}

const DB = 'rungvault-offline';
const STORE = 'photos';

function open(): Promise<IDBDatabase> {
  return new Promise((resolve, reject) => {
    const r = indexedDB.open(DB, 1);
    r.onupgradeneeded = () => r.result.createObjectStore(STORE, { keyPath: 'id' });
    r.onsuccess = () => resolve(r.result);
    r.onerror = () => reject(r.error);
  });
}

const run = <T,>(mode: IDBTransactionMode, f: (s: IDBObjectStore) => IDBRequest<T>): Promise<T> =>
  open().then((db) => new Promise<T>((resolve, reject) => {
    const req = f(db.transaction(STORE, mode).objectStore(STORE));
    req.onsuccess = () => { resolve(req.result); db.close(); };
    req.onerror = () => { reject(req.error); db.close(); };
  }));

export const idbStore: QueueStore = {
  add: (p) => run('readwrite', (s) => s.put(p)).then(() => undefined),
  all: () => run('readonly', (s) => s.getAll() as IDBRequest<QueuedPhoto[]>).then((x) => x.sort((a, b) => a.at - b.at)),
  remove: (id) => run('readwrite', (s) => s.delete(id)).then(() => undefined),
};

/** True when the request never reached the server (no network), as opposed to an answer such as 403. */
export const isNetworkError = (e: unknown) => !(e instanceof HttpError) && (e instanceof TypeError || (e as Error)?.name === 'TypeError');

export async function enqueue(store: QueueStore, equipmentId: string, file: File, versionId?: string): Promise<void> {
  await store.add({ id: newId(), equipmentId, versionId, name: file.name, blob: file, at: Date.now() });
  window.dispatchEvent(new Event('rv-queue'));
}

/**
 * Sends the waiting photos in order. The id of each queued photo is its operation id, so a photo whose answer was lost on the way
 * is not stored twice. Stops at the first network problem or sign-in request; a photo the server refuses for good is dropped.
 */
export async function flush(store: QueueStore, send: (p: QueuedPhoto) => Promise<unknown> = (p) => api.addAttachment(p.equipmentId, new File([p.blob], p.name), p.versionId, p.id)): Promise<{ sent: number; dropped: number; left: number }> {
  let sent = 0, dropped = 0;
  for (const p of await store.all()) {
    try { await send(p); await store.remove(p.id); sent++; }
    catch (e) {
      if (e instanceof HttpError && e.status !== 401 && e.status !== 403 && e.status < 500) { await store.remove(p.id); dropped++; continue; }
      break;
    }
  }
  const left = (await store.all()).length;
  if (sent + dropped > 0) window.dispatchEvent(new Event('rv-queue'));
  return { sent, dropped, left };
}
