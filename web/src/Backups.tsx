import { useEffect, useState } from 'react';
import { api, HttpError, type BackupInfo, type BackupSchedule } from './api';
import { t, type Locale } from './i18n';

const fmtSize = (n: number) => (n > 1073741824 ? `${(n / 1073741824).toFixed(1)} GB` : n > 1048576 ? `${(n / 1048576).toFixed(1)} MB` : n > 1024 ? `${(n / 1024).toFixed(1)} KB` : `${n} B`);

export function Backups({ locale, onClose, onRestored }: { locale: Locale; onClose: () => void; onRestored: () => void }) {
  const L = (k: string) => t(k, locale);
  const [rows, setRows] = useState<BackupInfo[]>([]);
  const [pw, setPw] = useState('');
  const [msg, setMsg] = useState('');
  const [err, setErr] = useState('');
  const [target, setTarget] = useState<string | null>(null);
  const [tpw, setTpw] = useState('');
  const [confirmText, setConfirmText] = useState('');
  const [valid, setValid] = useState(false);

  const [sched, setSched] = useState<BackupSchedule | null>(null);
  useEffect(() => { api.backupSchedule().then(setSched).catch((e) => setErr(e.message)); }, []);
  const saveSched = () => sched && guard(async () => {
    if (!/^([01]\d|2[0-3]):[0-5]\d$/.test(sched.timeOfDay) || !(sched.keep >= 1 && sched.keep <= 365)) { setErr(L('bk.schedInvalid')); return; }
    setSched(await api.saveBackupSchedule({ enabled: sched.enabled, timeOfDay: sched.timeOfDay, keep: sched.keep }));
    setMsg(L('bk.schedSaved'));
  });

  const load = () => api.backups().then(setRows).catch((e) => setErr(e.message));
  useEffect(() => { load(); }, []);

  const explain = (e: unknown) => {
    if (e instanceof HttpError) {
      if (e.code === 'password_required') return L('bk.pwNeeded');
      if (e.code === 'wrong_password') return L('bk.wrongPw');
      if (e.code === 'too_new') return L('bk.tooNew');
      if (e.code === 'invalid') return L('bk.invalid');
    }
    return (e as Error).message;
  };
  const guard = async (p: () => Promise<void>) => { setErr(''); setMsg(''); try { await p(); } catch (e) { setErr(explain(e)); } };

  const create = () => guard(async () => { await api.createBackup(pw || null); setPw(''); setMsg(L('bk.created')); await load(); });
  const upload = (f?: File) => f && guard(async () => { await api.uploadBackup(f); setMsg(L('bk.uploaded')); await load(); });
  const pick = (name: string) => { setTarget(name); setTpw(''); setConfirmText(''); setValid(false); setMsg(''); setErr(''); };
  const inspect = () => target && guard(async () => {
    const s = await api.inspectBackup(target, tpw || null);
    setValid(true);
    setMsg(L('bk.summary').replace('{date}', new Date(s.createdAt).toLocaleString(locale)).replace('{provider}', s.sourceProvider)
      .replace('{rows}', String(s.totalRows)).replace('{files}', String(s.blobCount)).replace('{size}', fmtSize(s.blobBytes)));
  });
  const restore = () => target && guard(async () => {
    const r = await api.restoreBackup(target, tpw || null, confirmText);
    alert(L('bk.restored').replace('{name}', r.safetyCopy.name));
    onRestored();
  });

  return (
    <div className="overlay" role="dialog" aria-label={L('bk.title')}>
      <div className="dialog wide">
        <h3>{L('bk.title')}</h3>
        <div className="newuser">
          <input type="password" placeholder={L('bk.password')} value={pw} onChange={(e) => setPw(e.target.value)} autoComplete="new-password" style={{ width: 280 }} />
          <button onClick={create}>{L('bk.create')}</button>
          <label className="inline">{L('bk.upload')} <input type="file" accept=".rvbackup" onChange={(e) => upload(e.target.files?.[0])} /></label>
        </div>
        <table>
          <thead><tr><th>{L('bk.name')}</th><th>{L('bk.size')}</th><th>{L('bk.date')}</th><th>{L('bk.encrypted')}</th><th /></tr></thead>
          <tbody>
            {rows.length === 0 && <tr><td colSpan={5} className="hint">{L('bk.none')}</td></tr>}
            {rows.map((b) => (
              <tr key={b.name} className={target === b.name ? 'sel' : ''}>
                <td>{b.name}</td><td>{fmtSize(b.size)}</td><td>{new Date(b.createdAt).toLocaleString(locale)}</td><td>{b.encrypted ? '🔒' : ''}</td>
                <td><a href={api.backupDownloadUrl(b.name)}>{L('bk.download')}</a> · <button onClick={() => pick(b.name)}>{L('bk.restore')}…</button></td>
              </tr>))}
          </tbody>
        </table>
        {target && (
          <div className="restore">
            <strong>{target}</strong>
            <input type="password" placeholder={L('bk.restorePw')} value={tpw} onChange={(e) => { setTpw(e.target.value); setValid(false); }} autoComplete="off" />
            <button onClick={inspect}>{L('bk.inspect')}</button>
            {valid && (
              <>
                <p className="error">{L('bk.restoreWarn')}</p>
                <input placeholder={L('bk.confirmWord')} value={confirmText} onChange={(e) => setConfirmText(e.target.value)} aria-label="confirm" />
                <button onClick={restore} disabled={confirmText !== 'RESTORE'}>{L('bk.restore')}</button>
              </>
            )}
          </div>
        )}
        {sched && (
          <fieldset className="restore">
            <legend>{L('bk.sched')}</legend>
            <label className="inline"><input type="checkbox" checked={sched.enabled} onChange={(e) => setSched({ ...sched, enabled: e.target.checked })} /> {L('bk.schedOn')}</label>{' '}
            <label className="inline">{L('bk.schedTime')} <input type="time" value={sched.timeOfDay} onChange={(e) => setSched({ ...sched, timeOfDay: e.target.value })} /></label>{' '}
            <label className="inline">{L('bk.schedKeep')} <input type="number" min={1} max={365} value={sched.keep} onChange={(e) => setSched({ ...sched, keep: Number(e.target.value) })} style={{ width: 70 }} /></label>{' '}
            <button onClick={saveSched}>{L('bk.schedSave')}</button>
            {sched.last && <p className={sched.last.ok ? 'hint' : 'error'} role={sched.last.ok ? 'status' : 'alert'}>{L(sched.last.ok ? 'bk.lastOk' : 'bk.lastFail').replace('{date}', new Date(sched.last.at).toLocaleString(locale))}{sched.last.ok ? '' : ` ${sched.last.details ?? ''}`}</p>}
            <p className="hint">{sched.passwordConfigured ? L('bk.schedPwSet') : L('bk.schedPwNone')} {L('bk.schedRunning')}</p>
          </fieldset>
        )}
        {msg && <div role="status">{msg}</div>}
        {err && <div className="error">{err}</div>}
        <div className="buttons"><button onClick={onClose}>{L('users.close')}</button></div>
      </div>
    </div>
  );
}
