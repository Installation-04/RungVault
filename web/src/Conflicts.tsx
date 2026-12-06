import { useEffect, useState } from 'react';
import { api, type Conflict, type ConflictVersion } from './api';
import { t, type Locale } from './i18n';

export function Conflicts({ locale, onClose, onResolved }: { locale: Locale; onClose: () => void; onResolved: () => void }) {
  const L = (k: string) => t(k, locale);
  const [rows, setRows] = useState<Conflict[]>([]);
  const [err, setErr] = useState('');
  const load = () => api.conflicts().then(setRows).catch((e) => setErr(e.message));
  useEffect(() => { load(); }, []);
  const choose = async (c: Conflict, v: ConflictVersion) => {
    setErr('');
    try { await api.resolveConflict(c.id, v.id); await load(); onResolved(); } catch (e) { setErr((e as Error).message); }
  };
  const card = (c: Conflict, v: ConflictVersion, label: string) => (
    <div className="card">
      <strong>{label}</strong>
      <div>{L('cf.version').replace('{n}', String(v.number))}{c.current === v.id && <em> ({L('cf.current')})</em>}</div>
      <div>{v.originalName} · {new Date(v.createdAt).toLocaleString(locale)}</div>
      <div>{v.comment}</div>
      <a href={api.downloadUrl(v.id)}>{L('tb.download')}</a>{' '}
      {c.current !== v.id && <button onClick={() => choose(c, v)}>{L('cf.use')}</button>}
    </div>
  );
  return (
    <div className="overlay" role="dialog" aria-label={L('cf.title')}>
      <div className="dialog wide">
        <h3>{L('cf.title')}</h3>
        <p className="hint">{L('cf.explain')}</p>
        {err && <div className="error" role="alert">{err}</div>}
        {rows.length === 0 && <p className="hint">{L('cf.none')}</p>}
        {rows.map((c) => (
          <div key={c.id} className="conflict">
            <h4>{c.itemName}</h4>
            <div className="pair">{card(c, c.server, L('cf.server'))}{card(c, c.incoming, L('cf.incoming'))}</div>
          </div>
        ))}
        <div className="buttons"><button onClick={onClose}>{L('users.close')}</button></div>
      </div>
    </div>
  );
}
