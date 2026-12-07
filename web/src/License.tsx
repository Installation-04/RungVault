import { useEffect, useState } from 'react';
import { api, type LicenseView } from './api';
import { errorText } from './errors';
import { t, type Locale } from './i18n';

const lim = (n: number | null, L: (k: string) => string) => (n === null ? L('lic.unlimited') : String(n));

/** One-line notice shown to everyone when the license needs attention; null when all is well. */
export function licenseNotice(v: LicenseView | null, L: (k: string) => string): string | null {
  if (!v) return null;
  const n = String(v.daysLeft ?? '');
  const problem = v.problem !== 'none' ? `${L(`lic.problem.${v.problem}`)} ` : '';
  if (v.state === 'trial') return `${problem}${L('lic.banner.trial').replace('{n}', n)}`;
  if (v.state === 'grace') return L('lic.banner.grace').replace('{n}', n);
  if (v.state === 'community') return `${problem}${L('lic.banner.community')}`;
  if (v.expiringSoon) return L('lic.banner.expiring').replace('{n}', n);
  return null;
}

export function License({ locale, onClose, onChanged }: { locale: Locale; onClose: () => void; onChanged: (v: LicenseView) => void }) {
  const L = (k: string) => t(k, locale);
  const [v, setV] = useState<LicenseView | null>(null);
  const [msg, setMsg] = useState('');
  const [err, setErr] = useState('');
  const [code, setCode] = useState('');
  const [busy, setBusy] = useState(false);
  useEffect(() => { api.license().then(setV).catch((e) => setErr(errorText(e, locale))); }, [locale]);

  const guard = async (p: () => Promise<void>) => { setErr(''); setMsg(''); try { await p(); } catch (e) { setErr(errorText(e, locale)); } };
  const activate = async () => { setBusy(true); await guard(async () => { apply(await api.activateLicense(code)); setCode(''); setMsg(L('lic.activated')); }); setBusy(false); };
  const apply = (nv: LicenseView) => { setV(nv); onChanged(nv); };
  const importFile = (f?: File) => f && guard(async () => { apply(await api.importLicense(await f.text())); setMsg(L('lic.imported')); });
  const revocations = (f?: File) => f && guard(async () => { const r = await api.importRevocations(await f.text()); apply(await api.license()); setMsg(L('lic.revocationsDone').replace('{n}', String(r.count))); });
  const remove = () => { if (!confirm(L('lic.removeConfirm'))) return; void guard(async () => { await api.removeLicense(); apply(await api.license()); setMsg(L('lic.removed')); }); };
  const copy = () => v && navigator.clipboard?.writeText(v.installationId).then(() => setMsg(L('lic.copied')));
  const day = (d: string | null) => (d ? new Date(`${d}T00:00:00`).toLocaleDateString(locale) : L('lic.never'));

  return (
    <div className="overlay" role="dialog" aria-label={L('lic.title')}>
      <div className="dialog wide">
        <h3>{L('lic.title')}</h3>
        {v && (
          <>
            <p><strong>{L(`lic.state.${v.state}`)}</strong>{licenseNotice(v, L) ? ` — ${licenseNotice(v, L)}` : ''}</p>
            {v.licenseId && (
              <table>
                <tbody>
                  <tr><th>{L('lic.customer')}</th><td>{v.customer}</td></tr>
                  <tr><th>{L('lic.kind')}</th><td>{L(`lic.kind.${v.kind}`)}{v.tier ? ` · ${v.tier}` : ''}</td></tr>
                  <tr><th>{L('lic.edition')}</th><td>{L(`lic.edition.${v.licenseEdition}`)}</td></tr>
                  <tr><th>{L('lic.expires')}</th><td>{day(v.expires)}</td></tr>
                  <tr><th>{L('lic.maintenance')}</th><td>{v.maintenanceUntil ? day(v.maintenanceUntil) : L('lic.allVersions')}</td></tr>
                  <tr><th>{L('lic.id')}</th><td>{v.licenseId}{v.boundToInstallation ? ` · ${L('lic.bound')}` : ''}</td></tr>
                </tbody>
              </table>
            )}
            <table>
              <thead><tr><th /><th>{L('lic.used')}</th><th>{L('lic.allowed')}</th></tr></thead>
              <tbody>
                {(['users', 'clients', 'devices', 'concurrent'] as const).map((k) => (
                  <tr key={k}><td>{L(`lic.limit.${k}`)}</td><td>{v.usage[k]}</td><td>{lim(v.limits[k], L)}</td></tr>))}
                <tr><td>{L('lic.modules')}</td><td colSpan={2}>{v.modules.length ? v.modules.map((m) => L(`lic.module.${m}`)).join(', ') : L('lic.none')}</td></tr>
              </tbody>
            </table>
            <p className="hint">{L('lic.installation')}: <code>{v.installationId}</code> <button onClick={copy}>{L('lic.copy')}</button></p>
            <p className="hint">{L('lic.readable')}</p>
          </>
        )}
        {v?.onlineActivation && (
          <div className="newuser">
            <input placeholder={L('lic.code')} value={code} onChange={(e) => setCode(e.target.value)} autoComplete="off" style={{ width: 240 }} />
            <button onClick={activate} disabled={busy || code.trim().length < 4}>{L('lic.activate')}</button>
            <span className="hint">{L('lic.activateHelp').replace('{host}', v.activationHost ?? '')}</span>
          </div>
        )}
        <div className="newuser">
          <label className="inline">{L('lic.import')} <input type="file" accept=".rvlic,application/json" onChange={(e) => { importFile(e.target.files?.[0]); e.target.value = ''; }} /></label>
          <a href={api.licenseRequestUrl()}>{L('lic.request')}</a>
          {v?.licenseId && <button onClick={remove}>{L('lic.remove')}</button>}
        </div>
        <p className="hint">{L('lic.requestHelp')}</p>
        <div className="newuser">
          <label className="inline">{L('lic.revocations')} <input type="file" accept=".rvrev,application/json" onChange={(e) => { revocations(e.target.files?.[0]); e.target.value = ''; }} /></label>
        </div>
        {msg && <div role="status">{msg}</div>}
        {err && <div className="error">{err}</div>}
        <div className="buttons"><button onClick={onClose}>{L('users.close')}</button></div>
      </div>
    </div>
  );
}
