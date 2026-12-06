import { useEffect, useState } from 'react';
import { api, type ReviewComment } from './api';
import { t, type Locale } from './i18n';

export function VersionComments({ versionId, number, locale, canWrite, onClose }: { versionId: string; number: number; locale: Locale; canWrite: boolean; onClose: () => void }) {
  const L = (k: string) => t(k, locale);
  const [rows, setRows] = useState<ReviewComment[]>([]);
  const [text, setText] = useState('');
  const [err, setErr] = useState('');
  const load = () => api.comments(versionId).then(setRows).catch((e) => setErr(e.message));
  useEffect(() => { load(); }, [versionId]); // eslint-disable-line react-hooks/exhaustive-deps
  const post = async () => {
    setErr('');
    try { await api.addComment(versionId, text); setText(''); await load(); } catch (e) { setErr((e as Error).message); }
  };
  return (
    <div className="overlay" role="dialog" aria-label={L('vs.comments')}>
      <div className="dialog wide">
        <h3>{L('vs.commentsTitle').replace('{n}', String(number))}</h3>
        {err && <div className="error" role="alert">{err}</div>}
        {rows.length === 0 && <p className="hint">{L('vs.noComments')}</p>}
        {rows.map((c) => <div key={c.id} className="card"><small>{c.authorName} · {new Date(c.createdAt).toLocaleString(locale)}</small><div style={{ whiteSpace: 'pre-wrap' }}>{c.text}</div></div>)}
        {canWrite && <><textarea rows={3} value={text} placeholder={L('vs.addComment')} onChange={(e) => setText(e.target.value)} /><div className="buttons"><button disabled={!text.trim()} onClick={post}>{L('vs.post')}</button></div></>}
        <div className="buttons"><button onClick={onClose}>{L('users.close')}</button></div>
      </div>
    </div>
  );
}
