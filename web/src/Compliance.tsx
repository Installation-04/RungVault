import { useEffect, useState } from 'react';
import { complianceApi, type ComplianceResult } from './api';
import { t, type Locale } from './i18n';

const kinds = ['never', 'stale', 'noReference', 'outOfReference', 'noProduction', 'duplicateIp', 'noIp', 'noSerial', 'longLock'];

/** What an audit would ask for, device by device: backups, reference and production versions, addresses, serial numbers. Printable. */
export function Compliance({ locale, onOpenDevice, onClose }: { locale: Locale; onOpenDevice: (id: string) => void; onClose: () => void }) {
  const L = (k: string) => t(k, locale);
  const [days, setDays] = useState(30);
  const [res, setRes] = useState<ComplianceResult | null>(null);
  const [only, setOnly] = useState('');
  const [err, setErr] = useState('');
  useEffect(() => { complianceApi.get(days).then(setRes).catch((e) => setErr((e as Error).message)); }, [days]);
  const shown = res ? res.devices.filter((d) => !only || d.issues.includes(only)) : [];
  const pct = res && res.total > 0 ? Math.round((res.compliant / res.total) * 100) : 100;
  return (
    <div className="overlay" role="dialog" aria-label={L('cp.title')}>
      <div className="dialog wide">
        <h3>{L('cp.title')}</h3>
        {res && <p role="status"><strong>{pct}%</strong> — {L('cp.summary').replace('{ok}', String(res.compliant)).replace('{total}', String(res.total))}</p>}
        <div className="newuser">
          <label className="inline">{L('ov.staleAfter')} <input type="number" min={1} max={3650} value={days} onChange={(e) => setDays(Math.max(1, Number(e.target.value) || 30))} style={{ width: 70 }} /> {L('ov.days')}</label>
          <select aria-label={L('cp.filter')} value={only} onChange={(e) => setOnly(e.target.value)}>
            <option value="">{L('cp.all')}</option>
            {kinds.map((k) => <option key={k} value={k}>{L(`cp.k.${k}`)} ({res?.counts[k] ?? 0})</option>)}
          </select>
        </div>
        {err && <div className="error" role="alert">{err}</div>}
        {res && res.devices.length === 0 && <p className="hint">{L('cp.none')}</p>}
        {shown.length > 0 && (
          <table>
            <thead><tr><th>{L('ov.device')}</th><th>{L('ov.where')}</th><th>{L('cp.review')}</th></tr></thead>
            <tbody>{shown.map((d) => (
              <tr key={d.id}>
                <td><button className="link" onClick={() => onOpenDevice(d.id)}>{d.name}</button></td>
                <td>{d.client} / {d.site} / {d.panel}</td>
                <td>{d.issues.map((i) => <div key={i}>• {L(`cp.k.${i}`)}</div>)}</td>
              </tr>))}</tbody>
          </table>
        )}
        <div className="buttons">
          <a href={complianceApi.reportUrl(days, locale)} target="_blank" rel="noreferrer">{L('cp.print')}</a>
          <button onClick={onClose}>{L('users.close')}</button>
        </div>
      </div>
    </div>
  );
}
