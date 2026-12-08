import { HttpError } from './api';
import { t, type Locale } from './i18n';

/** A message a person can read: license refusals are translated, anything else keeps the server's text. */
export function errorText(e: unknown, locale: Locale): string {
  if (e instanceof HttpError && e.code?.startsWith('license_')) {
    let body: { limit?: string; max?: number; module?: string } = {};
    try { body = JSON.parse(e.message); } catch { /* keep defaults */ }
    if (e.code === 'license_limit')
      return t('lic.err.limit', locale).replace('{max}', String(body.max ?? '')).replace('{what}', t(`lic.limit.${body.limit}`, locale));
    if (e.code === 'license_module') return t('lic.err.module', locale).replace('{module}', t(`lic.module.${body.module}`, locale));
    const k = `lic.err.${e.code.slice('license_'.length)}`;
    const msg = t(k, locale);
    if (msg !== k) return msg;
  }
  if (e instanceof HttpError && e.code?.startsWith('update_')) {
    const k = `upd.err.${e.code.slice('update_'.length)}`;
    const msg = t(k, locale);
    if (msg !== k) return msg;
  }
  return (e as Error).message;
}
