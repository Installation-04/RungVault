import { afterEach, expect, it, vi } from 'vitest';
import { newId } from './api';

afterEach(() => vi.unstubAllGlobals());

it('builds a UUID even where crypto.randomUUID is missing (plain HTTP)', () => {
  vi.stubGlobal('crypto', { getRandomValues: (a: Uint8Array) => { a.fill(7); return a; } });
  expect(newId()).toMatch(/^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/);
});
