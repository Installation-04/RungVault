import { useEffect, useState } from 'react';
import { api, type Manifest } from './api';
import { t, type Locale } from './i18n';

const fmtSize = (n: number) => (n > 1048576 ? `${(n / 1048576).toFixed(1)} MB` : n > 1024 ? `${(n / 1024).toFixed(1)} KB` : `${n} B`);
const LIMIT = 500;

export function ManifestView({ versionId, locale, onClose }: { versionId: string; locale: Locale; onClose: () => void }) {
  const L = (k: string) => t(k, locale);
  const [m, setM] = useState<Manifest | null>(null);
  const [err, setErr] = useState('');
  useEffect(() => { api.manifest(versionId).then(setM).catch((e) => setErr(e.message)); }, [versionId]);
  return (
    <div className="overlay" role="dialog" aria-label={L('mf.title')}>
      <div className="dialog wide">
        <h3>{L('mf.title')}</h3>
        {m && <p>{L('mf.files').replace('{count}', String(m.count)).replace('{size}', fmtSize(m.totalSize))}</p>}
        {err && <div className="error">{err}</div>}
        {m && (
          <table>
            <thead><tr><th>{L('mf.path')}</th><th>{L('col.size')}</th><th>{L('col.sha')}</th></tr></thead>
            <tbody>{m.entries.slice(0, LIMIT).map((e) => <tr key={e.path}><td>{e.path}</td><td>{fmtSize(e.size)}</td><td title={e.sha256}><code>{e.sha256.slice(0, 12)}…</code></td></tr>)}</tbody>
          </table>
        )}
        {m && m.entries.length > LIMIT && <p className="hint">{L('mf.more').replace('{n}', String(LIMIT))}</p>}
        <div className="buttons"><button onClick={onClose}>{L('users.close')}</button></div>
      </div>
    </div>
  );
}
