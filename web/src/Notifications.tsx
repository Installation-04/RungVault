import { useEffect, useState } from 'react';
import { api, type HandoverRow, type Notice } from './api';
import { t, type Locale } from './i18n';

type Tab = 'notes' | 'inbox' | 'sent';

export function Notifications({ locale, onClose, onChanged }: { locale: Locale; onClose: () => void; onChanged: () => void }) {
  const L = (k: string) => t(k, locale);
  const [tab, setTab] = useState<Tab>('notes');
  const [notes, setNotes] = useState<Notice[]>([]);
  const [rows, setRows] = useState<HandoverRow[]>([]);
  const [err, setErr] = useState('');
  const loadNotes = () => api.notices().then(setNotes).catch((e) => setErr(e.message));
  useEffect(() => { loadNotes(); }, []);
  useEffect(() => { if (tab !== 'notes') api.handovers(tab).then(setRows).catch((e) => setErr(e.message)); }, [tab]);

  const render = (n: Notice) => {
    let text = L(`nt.${n.kind}`);
    for (const [k, v] of Object.entries(n.data ?? {})) text = text.replace(`{${k}}`, v);
    return text;
  };
  const read = async (n: Notice) => { if (!n.readAt) { await api.readNotice(n.id); await loadNotes(); onChanged(); } };
  const readAll = async () => { await api.readAllNotices(); await loadNotes(); onChanged(); };
  const ack = async (h: HandoverRow) => { await api.acknowledge(h.id); setRows(await api.handovers('inbox')); };

  return (
    <div className="overlay" role="dialog" aria-label={L('nt.title')}>
      <div className="dialog wide">
        <h3>{L('nt.title')}</h3>
        <div className="tabs">
          {(['notes', 'inbox', 'sent'] as Tab[]).map((k) => <button key={k} className={tab === k ? 'active' : ''} onClick={() => setTab(k)}>{L(k === 'notes' ? 'nt.tabNotes' : k === 'inbox' ? 'nt.tabInbox' : 'nt.tabSent')}</button>)}
        </div>
        {err && <div className="error" role="alert">{err}</div>}
        {tab === 'notes' && (
          <>
            {notes.length === 0 && <p className="hint">{L('nt.none')}</p>}
            {notes.map((n) => (
              <div key={n.id} className="card" style={{ fontWeight: n.readAt ? 'normal' : 'bold' }}>
                <div>{render(n)}</div><small>{new Date(n.createdAt).toLocaleString(locale)}</small>
                {!n.readAt && <button className="link" onClick={() => read(n)}>✓</button>}
              </div>))}
            {notes.some((n) => !n.readAt) && <div className="buttons"><button onClick={readAll}>{L('nt.markAll')}</button></div>}
          </>)}
        {tab !== 'notes' && (
          <>
            {rows.length === 0 && <p className="hint">{L('nt.noHandovers')}</p>}
            {rows.map((h) => (
              <div key={h.id} className="card">
                <strong>{h.equipmentName}</strong>
                <small>{tab === 'inbox' ? L('nt.from').replace('{name}', h.from ?? '') : L('nt.to').replace('{name}', h.to ?? '')} · {new Date(h.createdAt).toLocaleString(locale)}</small>
                <div style={{ whiteSpace: 'pre-wrap' }}>{h.note}</div>
                <small>{L('nt.files').replace('{v}', String(h.versionIds.length)).replace('{a}', String(h.attachmentIds.length))}</small>
                {tab === 'inbox' && (h.acknowledgedAt ? <small>✓ {L('nt.acked')}</small> : <button onClick={() => ack(h)}>{L('nt.ack')}</button>)}
              </div>))}
          </>)}
        <div className="buttons"><button onClick={onClose}>{L('users.close')}</button></div>
      </div>
    </div>
  );
}
