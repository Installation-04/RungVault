import { useEffect, useState } from 'react';
import { api, type Conflict, type ConflictVersion, type MetaConflict } from './api';
import { t, type Locale } from './i18n';

const STATES = ['draft', 'validated', 'production', 'inreview'];

export function Conflicts({ locale, onClose, onResolved }: { locale: Locale; onClose: () => void; onResolved: () => void }) {
  const L = (k: string) => t(k, locale);
  const [rows, setRows] = useState<Conflict[]>([]);
  const [meta, setMeta] = useState<MetaConflict[]>([]);
  const [err, setErr] = useState('');
  const load = () => Promise.all([api.conflicts().then(setRows), api.metaConflicts().then(setMeta)]).catch((e) => setErr(e.message));
  useEffect(() => { load(); }, []);
  const choose = async (c: Conflict, v: ConflictVersion) => {
    setErr('');
    try { await api.resolveConflict(c.id, v.id); await load(); onResolved(); } catch (e) { setErr((e as Error).message); }
  };
  const decide = async (m: MetaConflict, choice: 'server' | 'incoming') => {
    setErr('');
    try { await api.resolveMeta(m.id, choice); await load(); onResolved(); } catch (e) { setErr((e as Error).message); }
  };
  const show = (m: MetaConflict, raw: string | null) => {
    if (m.field === 'DeletedAt') return raw === null || raw === 'null' ? L('cf.live') : L('cf.deleted');
    if (raw === null || raw === 'null') return L('cf.empty');
    try { const v: unknown = JSON.parse(raw); return m.field === 'State' ? L(`state.${STATES[v as number] ?? 'draft'}`) : String(v); } catch { return raw; }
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
        {rows.length === 0 && meta.length === 0 && <p className="hint">{L('cf.none')}</p>}
        {rows.map((c) => (
          <div key={c.id} className="conflict">
            <h4>{c.itemName}</h4>
            <div className="pair">{card(c, c.server, L('cf.server'))}{card(c, c.incoming, L('cf.incoming'))}</div>
          </div>
        ))}
        {meta.map((m) => (
          <div key={m.id} className="conflict">
            <h4>{m.label ?? m.entityType} · {L(`cf.field.${m.field}`)}</h4>
            <div className="pair">
              <div className="card"><strong>{L('cf.server')}</strong><div>{show(m, m.serverValue)}</div><button onClick={() => decide(m, 'server')}>{L('cf.keep')}</button></div>
              <div className="card"><strong>{L('cf.incoming')}</strong><div>{show(m, m.incomingValue)}</div><button onClick={() => decide(m, 'incoming')}>{L('cf.useThis')}</button></div>
            </div>
          </div>
        ))}
        <div className="buttons"><button onClick={onClose}>{L('users.close')}</button></div>
      </div>
    </div>
  );
}
