import fr from './fr-CA.json';
import en from './en.json';

export type Locale = 'fr-CA' | 'en';
export const locales: Locale[] = ['en', 'fr-CA'];
const catalogs: Record<Locale, Record<string, string>> = { 'fr-CA': fr, en };

export function t(key: string, locale: Locale = 'en'): string {
  return catalogs[locale][key] ?? key;
}
export const catalogKeys = (l: Locale) => Object.keys(catalogs[l]).sort();

/** Default from the system language: French variants map to fr-CA, anything else to English. */
export function detectLocale(lang: string | undefined): Locale {
  return lang?.toLowerCase().startsWith('fr') ? 'fr-CA' : 'en';
}
