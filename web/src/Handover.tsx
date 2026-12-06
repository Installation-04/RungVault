import { useEffect, useState } from 'react';
import { api, HttpError, type Attachment, type Item, type Recipient } from './api';
import { t, type Locale } from './i18n';

export function Handover({ equipmentId, items, locale, onClose, onDone }: { equipmentId: string; items: Item[]; locale: Locale; onClose: () => void; onDone: (msg: string) => void }) {
  const L = (k: string) => t(k, locale);
  const [people, setPeople] = useState<Recipient[]>([]);
  const [files, setFiles] = useState<Attachment[]>([]);
  const [to, setTo] = useState('');
  const [note, setNote] = useState('');
  const [vers, setVers] = useState<Set<string>>(new Set(items.map((i) => i.currentVersionId).filter((x): x is string => !!x)));
  const [atts, setAtts] = useState<Set<string>>(new Set());
  const [err, setErr] = useState('');
  useEffect(() => {
    api.recipients(equipmentId).then((r) => { setPeople(r); setTo(r[0]?.id ?? ''); }).catch((e) => setErr(e.message));
    api.attachments(equipmentId).then(setFiles).catch(() => setFiles([]));
  }, [equipmentId]);
  const flip = (s: Set<string>, id: string, set: (n: Set<string>) => void) => { const n = new Set(s); if (n.has(id)) n.delete(id); else n.add(id); set(n); };
  const send = async () => {
    setErr('');
    try { await api.createHandover(equipmentId, { toUserId: to, note, versionIds: [...vers], attachmentIds: [...atts] }); onDone(L('ho.sent')); onClose(); }
    catch (e) {
      if (e instanceof HttpError && e.code) { const k = `ho.err.${e.code}`; const m = L(k); setErr(m !== k ? m : e.message); } else setErr((e as Error).message);
    }
  };
  return (
    <div className="overlay" role="dialog" aria-label={L('ho.title')}>
      <div className="dialog wide">
        <h3>{L('ho.title')}</h3>
        {err && <div className="error" role="alert">{err}</div>}
        {people.length === 0 ? <p className="hint">{L('ho.noRecipients')}</p> : (
          <>
            <label>{L('ho.to')}<select value={to} onChange={(e) => setTo(e.target.value)}>{people.map((p) => <option key={p.id} value={p.id}>{p.displayName}</option>)}</select></label>
            <label>{L('ho.note')}<textarea rows={4} value={note} onChange={(e) => setNote(e.target.value)} /></label>
            <strong>{L('ho.versions')}</strong>
            {items.filter((i) => i.currentVersionId).map((i) => (
              <label key={i.id} className="inline"><input type="checkbox" checked={vers.has(i.currentVersionId!)} onChange={() => flip(vers, i.currentVersionId!, setVers)} /> {i.name}</label>))}
            {files.length > 0 && <strong>{L('ho.attachments')}</strong>}
            {files.map((a) => <label key={a.id} className="inline"><input type="checkbox" checked={atts.has(a.id)} onChange={() => flip(atts, a.id, setAtts)} /> {a.originalName}</label>)}
            <div className="buttons"><button disabled={!to || !note.trim()} onClick={send}>{L('ho.send')}</button></div>
          </>)}
        <div className="buttons"><button onClick={onClose}>{L('users.close')}</button></div>
      </div>
    </div>
  );
}
