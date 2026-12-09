import { useEffect, useState } from 'react';
import { api, HttpError, type Me } from './api';
import { t, type Locale } from './i18n';

export function Login({ locale, onDone }: { locale: Locale; onDone: (m: Me) => void }) {
  const L = (k: string) => t(k, locale);
  const [setup, setSetup] = useState<boolean | null>(null);
  const [username, setUsername] = useState('');
  const [displayName, setDisplayName] = useState('');
  const [password, setPassword] = useState('');
  const [totp, setTotp] = useState('');
  const [needCode, setNeedCode] = useState(false);
  const [err, setErr] = useState('');
  useEffect(() => { api.needsSetup().then((r) => setSetup(r.needsSetup)).catch(() => setSetup(false)); }, []);

  const submit = async (e: React.FormEvent) => {
    e.preventDefault(); setErr('');
    try { onDone(setup ? await api.setup(username, displayName || username, password) : await api.login(username, password, totp)); }
    catch (x) {
      const status = x instanceof HttpError ? x.status : 0;
      const code = x instanceof HttpError ? x.code : undefined;
      if (code === 'totp_required') { setNeedCode(true); return; } // not an error: the second step
      if (code === 'totp_invalid') { setNeedCode(true); setTotp(''); setErr(L('tf.invalid')); return; }
      setErr(status === 429 ? L('auth.lockedOut') : status === 401 ? L('auth.badLogin') : status === 402 ? L('lic.err.seats') : (x as Error).message);
    }
  };
  if (setup === null) return null;
  return (
    <div className="overlay login">
      <form className="dialog" onSubmit={submit}>
        <h3>{setup ? L('auth.setupTitle') : `RungVault — ${L('auth.signIn')}`}</h3>
        {setup && <p className="hint">{L('auth.setupHint')}</p>}
        <label>{L('auth.username')}<input autoFocus required value={username} onChange={(e) => setUsername(e.target.value)} autoComplete="username" /></label>
        {setup && <label>{L('auth.displayName')}<input value={displayName} onChange={(e) => setDisplayName(e.target.value)} /></label>}
        <label>{L('auth.password')}<input type="password" required value={password} onChange={(e) => setPassword(e.target.value)} autoComplete={setup ? 'new-password' : 'current-password'} /></label>
        {needCode && <label>{L('tf.code')}<input autoFocus inputMode="numeric" autoComplete="one-time-code" maxLength={7} value={totp} onChange={(e) => setTotp(e.target.value)} /></label>}
        {err && <div className="error">{err}</div>}
        <div className="buttons"><button type="submit">{L('auth.signIn')}</button></div>
      </form>
    </div>
  );
}
