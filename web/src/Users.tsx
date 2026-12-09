import { useEffect, useState } from 'react';
import { api, type TreeClient, type UserRow } from './api';
import { DirectoryTest } from './DirectoryTest';
import { t, type Locale } from './i18n';

const roles = ['Admin', 'Engineering', 'Technician', 'ReadOnly'] as const;

export function Users({ locale, clients, onClose }: { locale: Locale; clients: TreeClient[]; onClose: () => void }) {
  const L = (k: string) => t(k, locale);
  const [rows, setRows] = useState<UserRow[]>([]);
  const [err, setErr] = useState('');
  const [showDir, setShowDir] = useState(false);
  const [f, setF] = useState({ username: '', displayName: '', password: '', role: 'Technician' });
  const load = () => api.users().then(setRows).catch((e) => setErr(e.message));
  useEffect(() => { load(); }, []);
  const guard = async (p: Promise<unknown>) => { setErr(''); try { await p; await load(); } catch (e) { setErr((e as Error).message); } };

  const siteIdsOf = (c: TreeClient) => c.sites.map((x) => x.id);
  const toggle = (u: UserRow, id: string) => {
    const on = u.clientIds.includes(id);
    const c = clients.find((x) => x.id === id);
    guard(api.setAccess(u.id, on ? u.clientIds.filter((x) => x !== id) : [...u.clientIds, id], on && c ? u.siteIds.filter((s) => !siteIdsOf(c).includes(s)) : u.siteIds));
  };
  // A customer with no site ticked is open to all its sites; ticking some limits the person to those.
  const toggleSite = (u: UserRow, siteId: string) =>
    guard(api.setAccess(u.id, u.clientIds, u.siteIds.includes(siteId) ? u.siteIds.filter((x) => x !== siteId) : [...u.siteIds, siteId]));

  return (
    <div className="overlay" role="dialog" aria-label={L('users.title')}>
      <div className="dialog wide">
        <h3>{L('users.title')}</h3>
        <table>
          <thead><tr><th>{L('auth.username')}</th><th>{L('users.role')}</th><th>{L('users.customers')}</th><th>{L('users.active')}</th></tr></thead>
          <tbody>
            {rows.map((u) => (
              <tr key={u.id}>
                <td>{u.displayName} <small>({u.username})</small>{u.external && <small className="hint"> · {L('users.directory')}</small>}{u.totpEnabled && <small className="hint"> · {L('tf.badge')}</small>}</td>
                <td>{L(`role.${u.role}`)}</td>
                <td>{u.role === 'Admin' ? '—' : clients.map((c) => (
                  <div key={c.id}>
                    <label className="inline"><input type="checkbox" checked={u.clientIds.includes(c.id)} onChange={() => toggle(u, c.id)} /> {c.name}</label>
                    {u.clientIds.includes(c.id) && c.sites.length > 1 && (
                      <details>
                        <summary>{c.sites.some((x) => u.siteIds.includes(x.id)) ? L('users.someSites') : L('users.allSites')}</summary>
                        <small className="hint">{L('users.sitesHelp')}</small>
                        {c.sites.map((x) => <label key={x.id} className="inline" style={{ display: 'block' }}><input type="checkbox" checked={u.siteIds.includes(x.id)} onChange={() => toggleSite(u, x.id)} aria-label={`${c.name} / ${x.name}`} /> {x.name}</label>)}
                      </details>)}
                  </div>))}</td>
                <td><button onClick={() => guard(api.setActive(u.id, !u.isActive))}>{u.isActive ? L('users.deactivate') : L('users.activate')}</button>{' '}<button onClick={() => { const pw = window.prompt(L('pw.resetPrompt').replace('{user}', u.username)); if (pw) guard(api.resetPassword(u.id, pw).then(() => window.alert(L('pw.resetDone')))); }}>{L('pw.reset')}</button>{u.totpEnabled && <>{' '}<button onClick={() => { if (window.confirm(L('tf.resetConfirm').replace('{user}', u.username))) guard(api.resetTotp(u.id)); }}>{L('tf.reset')}</button></>}</td>
              </tr>))}
          </tbody>
        </table>
        <form className="newuser" onSubmit={(e) => { e.preventDefault(); guard(api.createUser({ ...f, clientIds: [] }).then(() => setF({ ...f, username: '', displayName: '', password: '' }))); }}>
          <strong>{L('users.new')}</strong>
          <input placeholder={L('auth.username')} required value={f.username} onChange={(e) => setF({ ...f, username: e.target.value })} />
          <input placeholder={L('auth.displayName')} required value={f.displayName} onChange={(e) => setF({ ...f, displayName: e.target.value })} />
          <input type="password" placeholder={L('auth.password')} required value={f.password} onChange={(e) => setF({ ...f, password: e.target.value })} autoComplete="new-password" />
          <select value={f.role} onChange={(e) => setF({ ...f, role: e.target.value })}>{roles.map((r) => <option key={r} value={r}>{L(`role.${r}`)}</option>)}</select>
          <button type="submit">{L('dlg.ok')}</button>
        </form>
        {err && <div className="error">{err}</div>}
        <div className="buttons"><button onClick={() => setShowDir(true)}>{L('dt.open')}</button><button onClick={onClose}>{L('users.close')}</button></div>
        {showDir && <DirectoryTest locale={locale} onClose={() => setShowDir(false)} />}
      </div>
    </div>
  );
}
