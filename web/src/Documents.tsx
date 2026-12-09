import { useEffect, useRef, useState } from 'react';
import { api, newId, type Attachment } from './api';
import { enqueue, idbStore, isNetworkError } from './offlineQueue';
import { t, type Locale } from './i18n';

const fmtSize = (n: number) => (n > 1048576 ? `${(n / 1048576).toFixed(1)} MB` : n > 1024 ? `${(n / 1024).toFixed(1)} KB` : `${n} B`);

export function Documents({ equipmentId, locale, canWrite, linkable, onError }: { equipmentId: string | null; locale: Locale; canWrite: boolean; linkable: { id: string; label: string }[]; onError: (m: string) => void }) {
  const L = (k: string) => t(k, locale);
  const [rows, setRows] = useState<Attachment[]>([]);
  const input = useRef<HTMLInputElement>(null);
  const camera = useRef<HTMLInputElement>(null);
  const [link, setLink] = useState('');
  const [waiting, setWaiting] = useState(0);
  const countWaiting = () => idbStore.all().then((q) => setWaiting(q.filter((p) => p.equipmentId === equipmentId).length)).catch(() => setWaiting(0));
  useEffect(() => {
    void countWaiting();
    const h = () => { void countWaiting(); void load(); };
    window.addEventListener('rv-queue', h);
    return () => window.removeEventListener('rv-queue', h);
  }, [equipmentId]); // eslint-disable-line react-hooks/exhaustive-deps
  const load = () => (equipmentId ? api.attachments(equipmentId).then(setRows).catch((e) => onError(e.message)) : setRows([]));
  useEffect(() => { load(); }, [equipmentId]); // eslint-disable-line react-hooks/exhaustive-deps

  if (!equipmentId) return <p className="hint">{L('att.selectDevice')}</p>;
  const add = async (files: FileList | null) => {
    for (const f of Array.from(files ?? [])) {
      try { await api.addAttachment(equipmentId, f, link || undefined, newId()); }
      catch (e) {
        if (isNetworkError(e)) { try { await enqueue(idbStore, equipmentId, f, link || undefined); } catch { onError(L('att.queueFailed')); } }
        else onError((e as Error).message);
      }
    }
    await load();
    if (input.current) input.current.value = '';
    if (camera.current) camera.current.value = '';
  };
  const del = async (a: Attachment) => {
    if (!confirm(L('att.confirmDelete'))) return;
    try { await api.deleteAttachment(a.id); await load(); } catch (e) { onError((e as Error).message); }
  };
  return (
    <div className="docs">
      <div className="docsbar">
        <strong>{L('att.title')}</strong>
        {canWrite && linkable.length > 0 && (
          <label className="inline">{L('att.linkTo')} <select value={link} onChange={(e) => setLink(e.target.value)}>
            <option value="">{L('att.noLink')}</option>
            {linkable.map((v) => <option key={v.id} value={v.id}>{v.label}</option>)}
          </select></label>)}
        {canWrite && <button onClick={() => input.current?.click()}>{L('tb.addPhoto')}</button>}
        {canWrite && <button onClick={() => camera.current?.click()}>{L('att.camera')}</button>}
        <input ref={input} type="file" multiple hidden onChange={(e) => add(e.target.files)} />
        <input ref={camera} type="file" accept="image/*" capture="environment" hidden onChange={(e) => add(e.target.files)} />
      </div>
      {waiting > 0 && <p className="hint" role="status">{L('att.waiting').replace('{n}', String(waiting))}</p>}
      {rows.length === 0 && <p className="hint">{L('att.none')}</p>}
      <div className="grid">
        {rows.map((a) => (
          <figure key={a.id}>
            {a.kind === 'photo'
              ? <a href={api.attachmentUrl(a.id, true)} target="_blank" rel="noreferrer"><img src={api.attachmentUrl(a.id, true)} alt={a.originalName} loading="lazy" /></a>
              : <div className="doc">📄</div>}
            <figcaption>
              <a href={api.attachmentUrl(a.id)}>{a.originalName}</a> <small>{fmtSize(a.sizeBytes)}</small>{a.versionLabel && <small className="hint"> · {L('att.of')} {a.versionLabel}</small>}
              {canWrite && <button className="link" onClick={() => del(a)}>{L('att.delete')}</button>}
            </figcaption>
          </figure>))}
      </div>
    </div>
  );
}
