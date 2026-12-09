import { useEffect, useState } from 'react';
import { api, HttpError, type ClientRow, type ConnStatus, type SyncPreview } from './api';
import { errorText } from './errors';
import { t, type Locale } from './i18n';

const fmtSize = (n: number) => (n > 1073741824 ? `${(n / 1073741824).toFixed(1)} GB` : n > 1048576 ? `${(n / 1048576).toFixed(1)} MB` : n > 1024 ? `${(n / 1024).toFixed(1)} KB` : `${n} B`);

export function Connection({ locale, onClose, onSynced }: { locale: Locale; onClose: () => void; onSynced: () => void }) {
  const L = (k: string) => t(k, locale);
  const [st, setSt] = useState<ConnStatus | null>(null);
  const [clients, setClients] = useState<ClientRow[]>([]);
  const [scope, setScope] = useState<Set<string>>(new Set());
  const [form, setForm] = useState({ serverUrl: 'https://', username: '', password: '', totp: '', deviceName: '', allowInsecure: false });
  const [preview, setPreview] = useState<SyncPreview | null>(null);
  const [msg, setMsg] = useState('');
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);

  const load = async () => {
    const s = await api.connStatus();
    setSt(s); setScope(new Set(s.scope));
    if (s.connected) setClients(await api.clientList());
  };
  useEffect(() => { load().catch((e) => setErr(e.message)); }, []);

  const explain = (e: unknown) => {
    if (e instanceof HttpError && e.code) { const k = `cx.err.${e.code}`; const m = L(k); if (m !== k) return m; }
    return errorText(e, locale);
  };
  const guard = async (p: () => Promise<void>) => {
    setErr(''); setMsg(''); setBusy(true);
    try { await p(); } catch (e) { setErr(explain(e)); } finally { setBusy(false); }
  };

  const connect = () => guard(async () => { setSt(await api.connect({ ...form, deviceName: form.deviceName || 'RungVault' })); setForm({ ...form, password: '', totp: '' }); await load(); });
  const doPreview = () => guard(async () => setPreview(await api.connPreview()));
  const sync = () => guard(async () => {
    const r = await api.connSync();
    setPreview(null);
    const parts = [L('cx.result').replace('{pushed}', String(r.pushed)).replace('{pulled}', String(r.pulled)).replace('{conflicts}', String(r.conflicts))];
    if (r.denied.length) parts.push(L('cx.denied').replace('{n}', String(r.denied.length)));
    if (r.rejected.length) parts.push(L('cx.rejected').replace('{n}', String(r.rejected.length)));
    setMsg(parts.join(' '));
    await load(); onSynced();
  });
  const saveScope = () => guard(async () => { setSt(await api.connScope([...scope])); setMsg(L('cx.saveScope') + ' ✓'); });
  const disconnect = () => { if (confirm(L('cx.confirmDisconnect'))) guard(async () => { await api.disconnect(); setPreview(null); await load(); }); };
  const toggle = (id: string) => { const n = new Set(scope); if (n.has(id)) n.delete(id); else n.add(id); setScope(n); };

  return (
    <div className="overlay" role="dialog" aria-label={L('cx.title')}>
      <div className="dialog wide">
        <h3>{L('cx.title')}</h3>
        {err && <div className="error" role="alert">{err}</div>}
        {msg && <div className="hint">{msg}</div>}
        {st && !st.connected && (
          <>
            <p className="hint">{L('cx.standalone')}</p>
            <label>{L('cx.server')}<input value={form.serverUrl} onChange={(e) => setForm({ ...form, serverUrl: e.target.value })} /></label>
            <label>{L('cx.user')}<input value={form.username} autoComplete="off" onChange={(e) => setForm({ ...form, username: e.target.value })} /></label>
            <label>{L('cx.pass')}<input type="password" value={form.password} autoComplete="new-password" onChange={(e) => setForm({ ...form, password: e.target.value })} /></label>
            <label>{L('tf.codeOptional')}<input inputMode="numeric" autoComplete="one-time-code" maxLength={7} value={form.totp} onChange={(e) => setForm({ ...form, totp: e.target.value })} /></label>
            <label>{L('cx.device')}<input value={form.deviceName} onChange={(e) => setForm({ ...form, deviceName: e.target.value })} /></label>
            <label className="inline"><input type="checkbox" checked={form.allowInsecure} onChange={(e) => setForm({ ...form, allowInsecure: e.target.checked })} /> {L('cx.insecure')}</label>
            <div className="buttons"><button disabled={busy} onClick={connect}>{L('cx.connect')}</button></div>
          </>
        )}
        {st?.connected && (
          <>
            <p>{L('cx.connected').replace('{server}', st.serverUrl ?? '')}<br />
              {L('cx.last').replace('{date}', st.lastSyncAt ? new Date(st.lastSyncAt).toLocaleString(locale) : L('cx.never'))}<br />
              {L('cx.pending').replace('{n}', String(st.pendingChanges))}</p>
            <div className="buttons" style={{ justifyContent: 'flex-start' }}>
              <button disabled={busy} onClick={doPreview}>{L('cx.preview')}</button>
              <button disabled={busy} onClick={sync}>{L('cx.sync')}</button>
              <button disabled={busy} onClick={disconnect}>{L('cx.disconnect')}</button>
            </div>
            {preview && (
              <div className="hint">
                <div>{L('cx.sendCounts').replace('{counts}', Object.entries(preview.toSend).map(([k, v]) => `${k} ${v}`).join(', ') || '0').replace('{size}', fmtSize(preview.bytesToSend))}</div>
                {preview.duplicateClients.length > 0 && <div>{L('cx.dupes').replace('{names}', preview.duplicateClients.join(', '))}</div>}
                {preview.blobsAlreadyOnServer > 0 && <div>{L('cx.known').replace('{n}', String(preview.blobsAlreadyOnServer))}</div>}
              </div>
            )}
            <h4>{L('cx.scope')}</h4>
            <p className="hint">{L('cx.scopeHint')}</p>
            {clients.map((c) => <label key={c.id} className="inline"><input type="checkbox" checked={scope.has(c.id)} onChange={() => toggle(c.id)} /> {c.name}</label>)}
            <div className="buttons" style={{ justifyContent: 'flex-start' }}><button disabled={busy} onClick={saveScope}>{L('cx.saveScope')}</button></div>
          </>
        )}
        <div className="buttons"><button onClick={onClose}>{L('users.close')}</button></div>
      </div>
    </div>
  );
}
