import { useState } from 'react';
import { api, type Me } from './api';
import { Qr } from './Qr';
import { t, type Locale } from './i18n';

/** Two-step verification with an authenticator app: scan the code, confirm with a current code; turning it off needs the password and a code. */
export function TwoFactor({ locale, me, onChange, onClose }: { locale: Locale; me: Me; onChange: (m: Me) => void; onClose: () => void }) {
  const L = (k: string) => t(k, locale);
  const [setup, setSetup] = useState<{ secret: string; uri: string } | null>(null);
  const [code, setCode] = useState('');
  const [password, setPassword] = useState('');
  const [err, setErr] = useState('');
  const guard = async (f: () => Promise<void>) => { setErr(''); try { await f(); setCode(''); setPassword(''); } catch (e) { setErr((e as { code?: string }).code === 'totp_invalid' ? L('tf.invalid') : (e as Error).message); } };

  return (
    <div className="overlay" role="dialog" aria-label={L('tf.title')}>
      <form className="dialog" onSubmit={(e) => e.preventDefault()}>
        <h3>{L('tf.title')}</h3>
        {me.totpEnabled ? (<>
          <p>{L('tf.on')}</p>
          {!me.external && <label>{L('auth.password')}<input type="password" value={password} onChange={(e) => setPassword(e.target.value)} autoComplete="current-password" /></label>}
          <label>{L('tf.code')}<input inputMode="numeric" autoComplete="one-time-code" maxLength={7} value={code} onChange={(e) => setCode(e.target.value)} /></label>
          <div className="buttons"><button type="submit" onClick={() => guard(async () => onChange(await api.totpDisable(password, code)))}>{L('tf.turnOff')}</button></div>
        </>) : setup ? (<>
          <p className="hint">{L('tf.scan')}</p>
          <div style={{ textAlign: 'center' }}><Qr text={setup.uri} size={180} label={L('tf.title')} /></div>
          <p className="hint">{L('tf.manual')} <code>{setup.secret}</code></p>
          <label>{L('tf.code')}<input autoFocus inputMode="numeric" autoComplete="one-time-code" maxLength={7} value={code} onChange={(e) => setCode(e.target.value)} /></label>
          <div className="buttons"><button type="submit" onClick={() => guard(async () => { onChange(await api.totpEnable(code)); setSetup(null); })}>{L('tf.confirm')}</button></div>
        </>) : (<>
          <p>{L('tf.off')}</p>
          <p className="hint">{L('tf.what')}</p>
          <div className="buttons"><button type="submit" onClick={() => guard(async () => setSetup(await api.totpSetup()))}>{L('tf.turnOn')}</button></div>
        </>)}
        {err && <div className="error" role="alert">{err}</div>}
        <div className="buttons"><button type="button" onClick={onClose}>{L('users.close')}</button></div>
      </form>
    </div>
  );
}
