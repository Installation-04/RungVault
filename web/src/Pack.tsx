import { useEffect, useState } from 'react';
import { api, packApi, type ClientRow } from './api';
import { errorText } from './errors';
import { t, type Locale } from './i18n';

export function Pack({ locale, onClose, onImported }: { locale: Locale; onClose: () => void; onImported: () => void }) {
  const L = (k: string) => t(k, locale);
  const [clients, setClients] = useState<ClientRow[]>([]);
  const [chosen, setChosen] = useState<Set<string>>(new Set());
  const [pw, setPw] = useState('');
  const [file, setFile] = useState<File | null>(null);
  const [msg, setMsg] = useState('');
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  useEffect(() => { api.clientList().then(setClients).catch((e) => setErr(e.message)); }, []);

  const toggle = (id: string) => setChosen((c) => { const n = new Set(c); if (n.has(id)) n.delete(id); else n.add(id); return n; });
  const run = async (f: () => Promise<void>) => {
    setErr(''); setMsg(''); setBusy(true);
    try { await f(); } catch (e) { setErr(errorText(e, locale)); } finally { setBusy(false); }
  };
  const doExport = () => run(async () => {
    const blob = await packApi.exportPack([...chosen], pw);
    const a = document.createElement('a');
    a.href = URL.createObjectURL(blob);
    a.download = `rungvault-${new Date().toISOString().slice(0, 10)}.rvpack`;
    a.click();
    URL.revokeObjectURL(a.href);
    setMsg(L('pk.exported'));
  });
  const doImport = () => run(async () => {
    if (!file) return;
    const r = await packApi.importPack(file, pw);
    const c = r.counts;
    setMsg(L('pk.imported').replace('{n}', String((c.created ?? 0) + (c.updated ?? 0))).replace('{c}', String(c.conflict ?? 0)).replace('{s}', String(c.exists ?? 0)));
    onImported();
  });

  return (
    <div className="overlay" role="dialog" aria-label={L('pk.title')}>
      <div className="dialog wide">
        <h3>{L('pk.title')}</h3>
        <p className="hint">{L('pk.explain')}</p>
        {err && <div className="error" role="alert">{err}</div>}
        {msg && <div className="hint" role="status">{msg}</div>}
        <label>{L('pk.password')}<input type="password" value={pw} onChange={(e) => setPw(e.target.value)} autoComplete="new-password" /></label>
        <h4>{L('pk.export')}</h4>
        {clients.map((c) => (
          <label key={c.id} className="check"><input type="checkbox" checked={chosen.has(c.id)} onChange={() => toggle(c.id)} /> {c.name}</label>
        ))}
        <div className="buttons"><button disabled={busy || chosen.size === 0 || pw.length < 8} onClick={doExport}>{L('pk.exportBtn')}</button></div>
        <h4>{L('pk.import')}</h4>
        <input type="file" accept=".rvpack" onChange={(e) => setFile(e.target.files?.[0] ?? null)} />
        <div className="buttons"><button disabled={busy || !file || pw.length === 0} onClick={doImport}>{L('pk.importBtn')}</button></div>
        <div className="buttons"><button onClick={onClose}>{L('users.close')}</button></div>
      </div>
    </div>
  );
}
