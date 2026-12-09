import { useEffect, useState } from 'react';
import { overviewApi, type InventoryRow } from './api';
import { t, type Locale } from './i18n';

/** Backup status of every device (freshness, duplicate addresses), with a search box and a CSV inventory. */
export function Overview({ locale, onClose }: { locale: Locale; onClose: () => void }) {
  const L = (k: string) => t(k, locale);
  const [rows, setRows] = useState<InventoryRow[]>([]);
  const [days, setDays] = useState(30);
  const [q, setQ] = useState('');
  const [hits, setHits] = useState<{ devices: InventoryRow[]; items: { id: string; name: string; device: string; client: string; site: string }[] } | null>(null);
  const [err, setErr] = useState('');

  useEffect(() => { overviewApi.inventory(days).then(setRows).catch((e) => setErr((e as Error).message)); }, [days]);
  useEffect(() => {
    if (q.trim().length < 2) { setHits(null); return; }
    const h = setTimeout(() => overviewApi.search(q.trim()).then(setHits).catch((e) => setErr((e as Error).message)), 250);
    return () => clearTimeout(h);
  }, [q]);

  const shown = hits ? hits.devices : rows;
  const count = (s: string) => rows.filter((r) => r.status === s).length;
  const dups = rows.filter((r) => r.duplicateIp).length;
  const badge = (s: string) => <span className={`badge st-${s}`}>{L(`ov.${s}`)}</span>;

  return (
    <div className="overlay" role="dialog" aria-label={L('ov.title')}>
      <div className="dialog wide">
        <h3>{L('ov.title')}</h3>
        <p className="hint">{L('ov.summary').replace('{fresh}', String(count('fresh'))).replace('{stale}', String(count('stale'))).replace('{never}', String(count('never'))).replace('{dup}', String(dups))}</p>
        <div className="newuser">
          <input type="search" aria-label={L('ov.search')} placeholder={L('ov.search')} value={q} onChange={(e) => setQ(e.target.value)} />
          <label className="inline">{L('ov.staleAfter')} <input type="number" min={1} max={3650} value={days} onChange={(e) => setDays(Math.max(1, Number(e.target.value) || 30))} style={{ width: 70 }} /> {L('ov.days')}</label>
        </div>
        {err && <div className="error" role="alert">{err}</div>}
        <table>
          <thead><tr><th>{L('ov.device')}</th><th>{L('ov.where')}</th><th>{L('f.ipAddress')}</th><th>{L('ov.lastBackup')}</th><th>{L('col.state')}</th></tr></thead>
          <tbody>
            {shown.map((r) => (
              <tr key={r.id}>
                <td>{r.name}<br /><small className="hint">{[r.manufacturer, r.model].filter(Boolean).join(' ')}</small></td>
                <td>{r.client} / {r.site} / {r.panel}</td>
                <td>{r.ipAddress ?? ''}{r.duplicateIp && <span className="badge st-stale" title={L('ov.dupHint')}> ⚠ {L('ov.dup')}</span>}</td>
                <td>{r.lastBackup ? new Date(r.lastBackup).toLocaleString(locale) : '—'}</td>
                <td>{badge(r.status)}{r.outOfReference > 0 && <span className="badge st-stale" title={L('ref.hint')}> ⚠ {L('ref.out')}</span>}</td>
              </tr>))}
          </tbody>
        </table>
        {hits && hits.items.length > 0 && (<>
          <h4>{L('ov.programs')}</h4>
          <ul>{hits.items.map((i) => <li key={i.id}>{i.name} <small className="hint">— {i.client} / {i.site} / {i.device}</small></li>)}</ul>
        </>)}
        {shown.length === 0 && <p className="hint">{L('ov.none')}</p>}
        <div className="buttons">
          <a href={overviewApi.csvUrl(days)} download>{L('ov.csv')}</a>
          <button onClick={onClose}>{L('users.close')}</button>
        </div>
      </div>
    </div>
  );
}
