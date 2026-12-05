import fr from './fr-CA.json';
import en from './en.json';

export type Locale = 'fr-CA' | 'en';
const catalogs: Record<Locale, Record<string, string>> = { 'fr-CA': fr, en };

export function t(key: string, locale: Locale = 'fr-CA'): string {
  return catalogs[locale][key] ?? key;
}
export const catalogKeys = (l: Locale) => Object.keys(catalogs[l]).sort();
