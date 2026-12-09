import { useState } from 'react';
import { api, type DirectoryTest as Result } from './api';
import { t, type Locale } from './i18n';

/** Checks the directory settings step by step (connect, secure channel, bind, lookup, role) so an administrator sees which one fails. Read-only. */
export function DirectoryTest({ locale, onClose }: { locale: Locale; onClose: () => void }) {
  const L = (k: string) => t(k, locale);
  const [username, setUsername] = useState('');
  const [password, setPassword] = useState('');
  const [res, setRes] = useState<Result | null>(null);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const run = async () => {
    setErr(''); setBusy(true);
    try { setRes(await api.directoryTest(username, password)); setPassword(''); } catch (e) { setErr((e as Error).message); } finally { setBusy(false); }
  };
  return (
    <div className="overlay" role="dialog" aria-label={L('dt.title')}>
      <form className="dialog" onSubmit={(e) => { e.preventDefault(); void run(); }}>
        <h3>{L('dt.title')}</h3>
        <p className="hint">{L('dt.help')}</p>
        <label>{L('auth.username')}<input value={username} onChange={(e) => setUsername(e.target.value)} autoComplete="off" /></label>
        <label>{L('auth.password')}<input type="password" value={password} onChange={(e) => setPassword(e.target.value)} autoComplete="off" /></label>
        <div className="buttons"><button type="submit" disabled={busy}>{L('dt.run')}</button></div>
        {res && !res.enabled && <p role="status">{L('dt.off')}</p>}
        {res?.enabled && (
          <ul aria-label={L('dt.steps')}>
            {res.steps.map((s) => <li key={s.step}>{s.ok ? '✓' : '✗'} <strong>{L(`dt.step.${s.step}`)}</strong>{s.detail ? <small> — {s.detail}</small> : null}</li>)}
            {res.role && <li>{L('dt.role')}: <strong>{L(`role.${res.role}`)}</strong></li>}
          </ul>
        )}
        {res?.enabled && <p role="status">{res.ok ? L('dt.ok') : L('dt.fail')}</p>}
        {err && <div className="error" role="alert">{err}</div>}
        <div className="buttons"><button type="button" onClick={onClose}>{L('users.close')}</button></div>
      </form>
    </div>
  );
}
