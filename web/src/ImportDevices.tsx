import { useState } from 'react';
import { api, type ImportResult } from './api';
import { t, type Locale } from './i18n';

/** Bulk creation of devices from a CSV file: the file is checked first (nothing is created), then confirmed. All or nothing. */
export function ImportDevices({ locale, panelId, onDone, onClose }: { locale: Locale; panelId: string; onDone: () => void; onClose: () => void }) {
  const L = (k: string) => t(k, locale);
  const [csv, setCsv] = useState<string | null>(null);
  const [check, setCheck] = useState<ImportResult | null>(null);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const code = (c: string) => { const m = L(`im.code.${c}`); return m === `im.code.${c}` ? c : m; };

  const pick = async (f?: File) => {
    setErr(''); setCheck(null); setCsv(null);
    if (!f) return;
    try { const text = await f.text(); setCsv(text); setCheck(await api.importDevices(panelId, text, true)); } catch (e) { setErr((e as Error).message); }
  };
  const run = async () => {
    if (!csv) return;
    setBusy(true); setErr('');
    try { const r = await api.importDevices(panelId, csv, false); if (r.failed > 0) setCheck(r); else { onDone(); } } catch (e) { setErr((e as Error).message); } finally { setBusy(false); }
  };
  const bad = (check?.lines ?? []).filter((l) => l.errors.length || l.warnings.length);

  return (
    <div className="overlay" role="dialog" aria-label={L('im.title')}>
      <div className="dialog wide">
        <h3>{L('im.title')}</h3>
        <p className="hint">{L('im.help')}</p>
        <label>{L('dlg.file')}<input type="file" accept=".csv,text/csv" onChange={(e) => void pick(e.target.files?.[0])} /></label>
        {check && <p>{L('im.summary').replace('{n}', String(check.lines.length)).replace('{bad}', String(check.failed))}</p>}
        {bad.length > 0 && (
          <table>
            <thead><tr><th>{L('im.line')}</th><th>{L('dlg.name')}</th><th>{L('im.issues')}</th></tr></thead>
            <tbody>{bad.map((l) => (
              <tr key={l.line}><td>{l.line}</td><td>{l.name}</td>
                <td>{l.errors.map((c) => <div key={c} className="error">{code(c)}</div>)}{l.warnings.map((c) => <div key={c} className="hint">⚠ {code(c)}</div>)}</td></tr>))}
            </tbody>
          </table>)}
        {err && <div className="error" role="alert">{err}</div>}
        <div className="buttons">
          <button disabled={!check || check.failed > 0 || busy} onClick={() => void run()}>{L('im.run')}</button>
          <button onClick={onClose}>{L('users.close')}</button>
        </div>
      </div>
    </div>
  );
}
