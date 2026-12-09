import { useEffect, useState } from 'react';
import { api, HttpError, type Compare, type FileChange, type Version } from './api';
import { t, type Locale } from './i18n';

export function DiffView({ versions, initialA, locale, onClose }: { versions: Version[]; initialA: string; locale: Locale; onClose: () => void }) {
  const L = (k: string) => t(k, locale);
  const sorted = [...versions].sort((x, y) => x.number - y.number);
  const [a, setA] = useState(initialA);
  // Compare against the newest version, or against the previous one when starting from the newest.
  const [b, setB] = useState(sorted.find((v) => v.id !== initialA && v.number === Math.max(...sorted.filter((x) => x.id !== initialA).map((x) => x.number)))?.id ?? '');
  const [res, setRes] = useState<Compare | null>(null);
  const [err, setErr] = useState('');
  const [file, setFile] = useState<{ path: string; res: Compare } | null>(null);
  const openFile = async (f: FileChange) => {
    setErr('');
    try { setFile({ path: f.path, res: await api.compareFile(a, b, f.path) }); }
    catch (e) { if (e instanceof HttpError && e.code) { const k = `cmp.err.${e.code}`; const m = L(k); setErr(m !== k ? m : e.message); } else setErr((e as Error).message); }
  };
  const run = async () => {
    setErr(''); setRes(null); setFile(null);
    try { setRes(await api.compare(a, b)); }
    catch (e) {
      if (e instanceof HttpError && e.code) { const k = `cmp.err.${e.code}`; const m = L(k); setErr(m !== k ? m : e.message); } else setErr((e as Error).message);
    }
  };
  useEffect(() => { if (a && b && a !== b) void run(); }, []); // eslint-disable-line react-hooks/exhaustive-deps
  const opt = (v: Version) => <option key={v.id} value={v.id}>v{v.number} · {v.comment.slice(0, 40)}</option>;
  return (
    <div className="overlay" role="dialog" aria-label={L('cmp.title')}>
      <div className="dialog wide" style={{ width: 'min(1000px, 95vw)' }}>
        <h3>{L('cmp.title')}</h3>
        <div className="newuser">
          <label className="inline">{L('cmp.from')} <select value={a} onChange={(e) => setA(e.target.value)}>{sorted.map(opt)}</select></label>
          <label className="inline">{L('cmp.to')} <select value={b} onChange={(e) => setB(e.target.value)}>{sorted.map(opt)}</select></label>
          <button disabled={!a || !b || a === b} onClick={run}>{L('cmp.run')}</button>
        </div>
        {err && <div className="error" role="alert">{err}</div>}
        {res && (res.identical ? <p className="hint">{L('cmp.same')}</p> : res.kind === 'archive' ? (
          <>
            <p className="hint">{L('cmp.files').replace('{added}', String(res.added)).replace('{removed}', String(res.removed)).replace('{changed}', String(res.changed ?? 0)).replace('{unchanged}', String(res.unchanged))}</p>
            <table>
              <thead><tr><th>{L('mf.path')}</th><th>{L('cmp.status')}</th><th>{L('col.size')}</th><th /></tr></thead>
              <tbody>{(res.files ?? []).map((f) => (
                <tr key={f.path}>
                  <td>{f.path}</td><td>{L(`cmp.st.${f.status}`)}</td>
                  <td>{f.sizeA ?? '—'} → {f.sizeB ?? '—'}</td>
                  <td><button onClick={() => openFile(f)}>{L('cmp.open')}</button></td>
                </tr>))}</tbody>
            </table>
            {file && <><h4>{file.path}</h4>{file.res.identical ? <p className="hint">{L('cmp.same')}</p> : <Hunks res={file.res} />}</>}
          </>
        ) : (
          <>
            <p className="hint">{L('cmp.stats').replace('{added}', String(res.added)).replace('{removed}', String(res.removed)).replace('{unchanged}', String(res.unchanged))}</p>
            <Hunks res={res} />
          </>))}
        <div className="buttons"><button onClick={onClose}>{L('users.close')}</button></div>
      </div>
    </div>
  );
}

function Hunks({ res }: { res: Compare }) {
  return (
    <div className="diff">
      {res.hunks.map((h, i) => (
        <div key={i} className="hunk">
          <div className="hunkhead">@@ −{h.aStart} +{h.bStart} @@</div>
          {h.lines.map((l, j) => (
            <div key={j} className={`dl ${l.op === '+' ? 'add' : l.op === '-' ? 'del' : ''}`}>
              <span className="ln">{l.a ?? ''}</span><span className="ln">{l.b ?? ''}</span><span className="op">{l.op === '=' ? ' ' : l.op}</span><code>{l.text}</code>
            </div>))}
        </div>))}
    </div>
  );
}
