import { useEffect, useState } from 'react';
import { auditApi, type AuditFilter, type AuditRow } from './api';
import { t, type Locale } from './i18n';

export function Audit({ locale, onClose }: { locale: Locale; onClose: () => void }) {
  const L = (k: string) => t(k, locale);
  const [f, setF] = useState<AuditFilter>({});
  const [applied, setApplied] = useState<AuditFilter>({});
  const [rows, setRows] = useState<AuditRow[]>([]);
  const [more, setMore] = useState(false);
  const [integrity, setIntegrity] = useState('');
  const [err, setErr] = useState('');

  const load = async (filter: AuditFilter, before?: number) => {
    setErr('');
    try {
      const page = await auditApi.list(filter, before);
      setRows((r) => (before ? [...r, ...page] : page));
      setMore(page.length === 100);
    } catch (e) { setErr((e as Error).message); }
  };
  useEffect(() => { void load({}); }, []);

  const apply = (e: React.FormEvent) => { e.preventDefault(); setApplied(f); void load(f); };
  const verify = async () => {
    setIntegrity('…');
    try {
      const r = await auditApi.verify();
      setIntegrity(r.intact ? L('au.intact') : L('au.broken').replace('{n}', String(r.firstBrokenSeq)));
    } catch (e) { setIntegrity(''); setErr((e as Error).message); }
  };

  return (
    <div className="overlay" role="dialog" aria-label={L('au.title')}>
      <div className="dialog wide">
        <h3>{L('au.title')}</h3>
        <form className="newuser" onSubmit={apply}>
          <input placeholder={L('au.action')} value={f.action ?? ''} onChange={(e) => setF({ ...f, action: e.target.value })} />
          <input placeholder={L('au.user')} value={f.user ?? ''} onChange={(e) => setF({ ...f, user: e.target.value })} />
          <label className="inline">{L('au.from')} <input type="date" value={f.from ?? ''} onChange={(e) => setF({ ...f, from: e.target.value })} /></label>
          <label className="inline">{L('au.to')} <input type="date" value={f.to ?? ''} onChange={(e) => setF({ ...f, to: e.target.value })} /></label>
          <button type="submit">{L('au.filter')}</button>
        </form>
        {err && <div className="error" role="alert">{err}</div>}
        <table>
          <thead><tr><th>#</th><th>{L('au.when')}</th><th>{L('au.user')}</th><th>{L('au.action')}</th><th>{L('au.details')}</th></tr></thead>
          <tbody>
            {rows.map((r) => (
              <tr key={r.seq}>
                <td>{r.seq}</td><td>{new Date(r.at).toLocaleString(locale)}</td><td>{r.username}</td><td><code>{r.action}</code></td><td>{r.details ?? ''}</td>
              </tr>))}
          </tbody>
        </table>
        {rows.length === 0 && <p className="hint">{L('au.none')}</p>}
        <div className="buttons">
          {more && <button onClick={() => void load(applied, rows[rows.length - 1]?.seq)}>{L('au.more')}</button>}
          <button onClick={verify}>{L('au.verify')}</button>
          <a href={auditApi.csvUrl(applied)} download>{L('au.csv')}</a>
          <button onClick={onClose}>{L('users.close')}</button>
        </div>
        {integrity && <div className="hint" role="status">{integrity}</div>}
      </div>
    </div>
  );
}
