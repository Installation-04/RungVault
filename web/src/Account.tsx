import { useState } from 'react';
import { api, HttpError, type Me } from './api';
import { t, type Locale } from './i18n';

/** Changing one's own password. When `forced` (an administrator reset it) the dialog cannot be dismissed. */
export function Account({ locale, forced, onDone, onClose }: { locale: Locale; forced: boolean; onDone: (me: Me) => void; onClose: () => void }) {
  const L = (k: string) => t(k, locale);
  const [cur, setCur] = useState('');
  const [next, setNext] = useState('');
  const [again, setAgain] = useState('');
  const [err, setErr] = useState('');
  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    setErr('');
    if (next !== again) { setErr(L('pw.mismatch')); return; }
    try { onDone(await api.changePassword(cur, next)); }
    catch (x) {
      const code = x instanceof HttpError ? x.code : undefined;
      setErr(code === 'wrong_password' ? L('pw.wrong') : code === 'password_too_short' ? L('pw.short') : code === 'password_unchanged' ? L('pw.same') : x instanceof HttpError && x.status === 429 ? L('pw.locked') : (x as Error).message);
    }
  };
  return (
    <div className="overlay" role="dialog" aria-label={L('pw.title')}>
      <form className="dialog" onSubmit={submit}>
        <h3>{L('pw.title')}</h3>
        {forced && <p className="hint">{L('pw.forced')}</p>}
        <label>{L('pw.current')}<input type="password" value={cur} onChange={(e) => setCur(e.target.value)} autoComplete="current-password" required /></label>
        <label>{L('pw.new')}<input type="password" value={next} onChange={(e) => setNext(e.target.value)} autoComplete="new-password" required minLength={10} /></label>
        <label>{L('pw.again')}<input type="password" value={again} onChange={(e) => setAgain(e.target.value)} autoComplete="new-password" required /></label>
        {err && <div className="error" role="alert">{err}</div>}
        <div className="buttons">
          <button type="submit">{L('dlg.ok')}</button>
          {!forced && <button type="button" onClick={onClose}>{L('dlg.cancel')}</button>}
        </div>
      </form>
    </div>
  );
}
