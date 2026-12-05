import { describe, expect, it } from 'vitest';
import { catalogKeys, detectLocale, t } from './index';

describe('i18n', () => {
  it('fr-CA et en ont exactement les mêmes clés', () => {
    expect(catalogKeys('en')).toEqual(catalogKeys('fr-CA'));
  });
  it('utilise HMI et non IHM', () => {
    for (const l of ['fr-CA', 'en'] as const)
      for (const k of catalogKeys(l)) expect(t(k, l)).not.toMatch(/\bIHM\b/);
  });
  it('detects the default locale from the system language', () => {
    expect(detectLocale('fr-CA')).toBe('fr-CA');
    expect(detectLocale('fr')).toBe('fr-CA');
    expect(detectLocale('en-US')).toBe('en');
    expect(detectLocale(undefined)).toBe('en');
  });
});
