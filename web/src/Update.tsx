import { useEffect, useRef, useState } from 'react';
import { api, type UpdateInfo } from './api';
import { errorText } from './errors';
import { t, type Locale } from './i18n';

type State = 'idle' | 'checking' | 'updating' | 'done' | 'timeout';
const INSTALL_COMMAND = 'curl -fsSLO https://github.com/Installation-04/RungVault/releases/latest/download/install-linux.sh\nsudo bash install-linux.sh upgrade';

/**
 * Update window (administrators). Nothing is sent until "Check now" is clicked. When the host can update itself (Linux install made with
 * the install script) "Update now" asks its update service and waits for the new version; the Windows app offers the installer
 * download; any other installation shows the command to run.
 */
export function Update({ locale, current, onClose }: { locale: Locale; current: string; onClose: () => void }) {
  const L = (k: string) => t(k, locale);
  const [info, setInfo] = useState<UpdateInfo | null>(null);
  const [state, setState] = useState<State>('idle');
  const [err, setErr] = useState('');
  const timer = useRef<ReturnType<typeof setInterval> | undefined>(undefined);
  useEffect(() => () => clearInterval(timer.current), []);

  const check = async () => {
    setErr(''); setState('checking');
    try { setInfo(await api.updateCheck()); } catch (x) { setErr(errorText(x, locale)); setInfo(null); }
    setState('idle');
  };

  const apply = async () => {
    if (!info || !confirm(L('upd.confirm').replace('{v}', info.latest))) return;
    setErr('');
    try { await api.updateApply(); } catch (x) { setErr(errorText(x, locale)); return; }
    setState('updating');
    const started = Date.now();
    timer.current = setInterval(async () => {
      try {
        const v = await (await fetch('/api/version', { cache: 'no-store' })).json() as { version?: string };
        if (v.version === info.latest) { clearInterval(timer.current); setState('done'); return; }
      } catch { /* the server is restarting */ }
      if (Date.now() - started > 5 * 60 * 1000) { clearInterval(timer.current); setState('timeout'); }
    }, 3000);
  };

  const installer = info?.assets.find((a) => a.name.endsWith('-setup.exe'));
  return (
    <div className="overlay" role="dialog" aria-label={L('upd.title')}>
      <div className="dialog wide">
        <h3>{L('upd.title')}</h3>
        <p>{L('upd.current')}: <strong>{info?.current ?? current}</strong></p>
        <p className="hint">{L('upd.privacy')}</p>
        {state !== 'updating' && state !== 'done' && <div className="buttons" style={{ justifyContent: 'flex-start' }}><button onClick={check} disabled={state === 'checking'}>{L(state === 'checking' ? 'upd.checking' : 'upd.check')}</button></div>}
        {err && <div className="error" role="alert">{err}</div>}
        {info && !info.available && state === 'idle' && <p role="status">{L('upd.upToDate')} ({info.latest})</p>}
        {info?.available && state === 'idle' && <>
          <p role="status"><strong>{L('upd.available').replace('{v}', info.latest)}</strong> · <a href={info.url} target="_blank" rel="noopener noreferrer">{L('upd.release')}</a></p>
          {info.notes && <><strong>{L('upd.notes')}</strong><pre className="notes">{info.notes}</pre></>}
          {info.applySupported && <div className="buttons" style={{ justifyContent: 'flex-start' }}><button onClick={apply}>{L('upd.apply')}</button></div>}
          {!info.applySupported && info.edition === 'local' && <>
            <p>{L('upd.localHelp')}</p>
            {installer && <p><a href={installer.url} target="_blank" rel="noopener noreferrer">{L('upd.download')} ({installer.name})</a></p>}
          </>}
          {!info.applySupported && info.edition !== 'local' && <><p>{L('upd.cmdHelp')}</p><pre className="notes">{INSTALL_COMMAND}</pre></>}
        </>}
        {state === 'updating' && <p role="status">{L('upd.updating')}</p>}
        {state === 'done' && info && <><p role="status"><strong>{L('upd.done').replace('{v}', info.latest)}</strong></p><div className="buttons" style={{ justifyContent: 'flex-start' }}><button onClick={() => location.reload()}>{L('upd.reload')}</button></div></>}
        {state === 'timeout' && <div className="error" role="alert">{L('upd.timeout')}</div>}
        <div className="buttons"><button onClick={onClose}>{L('upd.close')}</button></div>
      </div>
    </div>
  );
}
