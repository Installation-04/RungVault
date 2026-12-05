import { useCallback, useEffect, useState } from 'react';
import { api, type Equipment, type Item, type TreeClient, type Version } from './api';
import { Dialog, type Field } from './Dialog';
import { detectLocale, locales, t, type Locale } from './i18n';

const tabs = ['tab.details', 'tab.history', 'tab.documents', 'tab.audit'] as const;
const types = ['plc', 'hmi', 'drive', 'managed_switch', 'other'];
const stateKey = ['draft', 'validated', 'production'];
type Sel = { kind: 'client' | 'site' | 'panel' | 'equipment'; id: string; clientId?: string; siteId?: string; panelId?: string };
type Dlg = { title: string; fields: Field[]; onSubmit: (v: Record<string, string>, f?: File) => Promise<void> } | null;

const fmtSize = (n: number) => (n > 1048576 ? `${(n / 1048576).toFixed(1)} MB` : n > 1024 ? `${(n / 1024).toFixed(1)} KB` : `${n} B`);
const stateOf = (v: Version) => (typeof v.state === 'number' ? stateKey[v.state] : String(v.state).toLowerCase());

export function App() {
  const [locale, setLocale] = useState<Locale>(() => detectLocale(navigator.language));
  const L = (k: string) => t(k, locale);
  const [tree, setTree] = useState<TreeClient[]>([]);
  const [sel, setSel] = useState<Sel | null>(null);
  const [eq, setEq] = useState<Equipment | null>(null);
  const [items, setItems] = useState<Item[]>([]);
  const [item, setItem] = useState<Item | null>(null);
  const [versions, setVersions] = useState<Version[]>([]);
  const [tab, setTab] = useState<(typeof tabs)[number]>('tab.details');
  const [dlg, setDlg] = useState<Dlg>(null);
  const [status, setStatus] = useState('');
  const [dark, setDark] = useState(() => matchMedia('(prefers-color-scheme: dark)').matches);

  const loadTree = useCallback(() => api.tree().then(setTree).catch((e) => setStatus(`${L('msg.error')}: ${e.message}`)), []); // eslint-disable-line react-hooks/exhaustive-deps
  useEffect(() => { loadTree(); }, [loadTree]);
  useEffect(() => { document.documentElement.dataset.theme = dark ? 'dark' : 'light'; }, [dark]);

  useEffect(() => {
    setItem(null); setVersions([]);
    if (sel?.kind === 'equipment') {
      api.equipment(sel.id).then(setEq); api.items(sel.id).then(setItems);
    } else { setEq(null); setItems([]); }
  }, [sel]);
  useEffect(() => { if (item) api.versions(item.id).then(setVersions); else setVersions([]); }, [item]);

  const run = async (p: Promise<unknown>, after?: () => void) => {
    try { await p; after?.(); } catch (e) { setStatus(`${L('msg.error')}: ${(e as Error).message}`); }
  };
  const refreshItems = () => sel && api.items(sel.id).then(setItems);
  const refreshVersions = () => item && api.versions(item.id).then(setVersions);

  const open = (d: NonNullable<Dlg>) => setDlg({ ...d, onSubmit: async (v, f) => { await d.onSubmit(v, f); setDlg(null); } });
  const nameField: Field = { key: 'name', label: L('dlg.name'), required: true };

  const newClient = () => open({ title: L('dlg.newClient'), fields: [nameField], onSubmit: async (v) => { await api.createClient(v.name); await loadTree(); } });
  const needSel = (kinds: Sel['kind'][]) => { if (!sel || !kinds.includes(sel.kind)) { setStatus(L('msg.needParent')); return false; } return true; };
  const newSite = () => needSel(['client', 'site', 'panel', 'equipment']) && open({ title: L('dlg.newSite'), fields: [nameField], onSubmit: async (v) => { await api.createSite(sel!.clientId ?? sel!.id, v.name); await loadTree(); } });
  const newPanel = () => needSel(['site', 'panel', 'equipment']) && open({ title: L('dlg.newPanel'), fields: [nameField], onSubmit: async (v) => { await api.createPanel(sel!.siteId ?? sel!.id, v.name); await loadTree(); } });
  const newEquipment = () => needSel(['panel', 'equipment']) && open({
    title: L('dlg.newEquipment'),
    fields: [nameField, { key: 'type', label: L('dlg.type'), type: 'select', options: types },
      ...['manufacturer', 'model', 'catalogNumber', 'serialNumber', 'firmware', 'ipAddress', 'subnetMask', 'gateway'].map((k) => ({ key: k, label: L(`f.${k}`) })),
      { key: 'vlan', label: L('f.vlan'), type: 'number' as const }, { key: 'requiredSoftware', label: L('f.requiredSoftware') },
      { key: 'requiredSoftwareVersion', label: L('f.requiredSoftwareVersion') }, { key: 'notes', label: L('f.notes') }],
    onSubmit: async (v) => {
      const body: Record<string, unknown> = { ...v, type: v.type ?? 'plc' };
      body.vlan = v.vlan ? Number(v.vlan) : null;
      for (const k of Object.keys(body)) if (body[k] === '') body[k] = null;
      await api.createEquipment(sel!.panelId ?? sel!.id, body); await loadTree();
    },
  });
  const newItem = () => needSel(['equipment']) && open({ title: L('dlg.newItem'), fields: [nameField], onSubmit: async (v) => { await api.createItem(sel!.id, v.name); await refreshItems(); } });
  const upload = (dropped?: File) => {
    if (!item) { setStatus(L('msg.selectItem')); return; }
    const fields: Field[] = [...(dropped ? [] : [{ key: 'file', label: L('dlg.file'), type: 'file' as const }]), { key: 'comment', label: L('dlg.comment'), required: true }];
    open({ title: L('dlg.upload'), fields, onSubmit: async (v, f) => {
      const file = dropped ?? f; if (!file) return;
      if (!v.comment?.trim()) throw new Error(L('msg.commentRequired'));
      await api.upload(item.id, file, v.comment); await refreshVersions(); setStatus(L('msg.uploaded'));
    } });
  };
  const download = () => { const v = versions[0]; if (v) location.href = api.downloadUrl(v.id); };

  const select = (s: Sel) => () => setSel(s);
  const cls = (k: string, id: string) => (sel?.kind === k && sel.id === id ? 'sel' : '');

  return (
    <div className="shell" onDragOver={(e) => e.preventDefault()} onDrop={(e) => { e.preventDefault(); const f = e.dataTransfer.files[0]; if (f) upload(f); }}>
      <nav className="menubar">
        {(['menu.file', 'menu.edit', 'menu.view', 'menu.tools', 'menu.help'] as const).map((m) => <span key={m}>{L(m)}</span>)}
        <button className="link" onClick={() => setDark(!dark)} aria-label="theme">{dark ? '☀' : '☾'}</button>
        <select aria-label={L('lang.label')} value={locale} onChange={(e) => setLocale(e.target.value as Locale)}>
          {locales.map((l) => <option key={l} value={l}>{l}</option>)}
        </select>
      </nav>
      <div className="toolbar">
        <button onClick={newClient}>{L('tb.newClient')}</button>
        <button onClick={newSite}>{L('tb.newSite')}</button>
        <button onClick={newPanel}>{L('tb.newPanel')}</button>
        <button onClick={newEquipment}>{L('tb.newEquipment')}</button>
        <button onClick={newItem}>{L('tb.newItem')}</button>
        <span className="sep" />
        <button onClick={() => upload()}>{L('tb.upload')}</button>
        <button onClick={download} disabled={!versions.length}>{L('tb.download')}</button>
        <button onClick={() => run(loadTree())}>{L('tb.refresh')}</button>
      </div>
      <div className="main">
        <aside className="tree">
          <strong>{L('tree.title')}</strong>
          <ul>
            {tree.map((c) => (
              <li key={c.id}>
                <div className={cls('client', c.id)} onClick={select({ kind: 'client', id: c.id, clientId: c.id })}>▾ {c.name}</div>
                <ul>{c.sites.map((s) => (
                  <li key={s.id}>
                    <div className={cls('site', s.id)} onClick={select({ kind: 'site', id: s.id, clientId: c.id, siteId: s.id })}>▾ {s.name}</div>
                    <ul>{s.panels.map((p) => (
                      <li key={p.id}>
                        <div className={cls('panel', p.id)} onClick={select({ kind: 'panel', id: p.id, clientId: c.id, siteId: s.id, panelId: p.id })}>▾ {p.name}</div>
                        <ul>{p.equipment.map((e) => (
                          <li key={e.id}>
                            <div className={cls('equipment', e.id)} onClick={select({ kind: 'equipment', id: e.id, clientId: c.id, siteId: s.id, panelId: p.id })} onDoubleClick={() => setTab('tab.details')}>▫ {e.name} <small>({L(`type.${e.type}`)})</small></div>
                          </li>))}
                        </ul>
                      </li>))}
                    </ul>
                  </li>))}
                </ul>
              </li>))}
          </ul>
        </aside>
        <section className="right">
          <div className="list">
            {sel?.kind !== 'equipment' ? <p className="hint">{L('msg.selectPanelOrDevice')}</p> : (
              <table>
                <thead><tr><th>{L('col.name')}</th><th>{L('col.version')}</th></tr></thead>
                <tbody>
                  {items.map((i) => (
                    <tr key={i.id} className={item?.id === i.id ? 'sel' : ''} onClick={() => setItem(i)}>
                      <td>{i.name}</td><td>{i.id === item?.id && versions[0] ? `v${versions[0].number}` : ''}</td>
                    </tr>))}
                </tbody>
              </table>
            )}
            {sel?.kind === 'equipment' && !items.length && <p className="hint">{L('msg.noItems')}</p>}
          </div>
          <div className="tabs" role="tablist">
            {tabs.map((k) => <button key={k} role="tab" aria-selected={tab === k} onClick={() => setTab(k)}>{L(k)}</button>)}
          </div>
          <div className="detail">
            {tab === 'tab.details' && (eq ? (
              <dl>
                {(['type', 'manufacturer', 'model', 'catalogNumber', 'serialNumber', 'firmware', 'ipAddress', 'subnetMask', 'gateway', 'vlan', 'requiredSoftware', 'requiredSoftwareVersion', 'notes'] as const).map((k) => (
                  <div key={k}><dt>{L(k === 'type' ? 'dlg.type' : `f.${k}`)}</dt><dd>{k === 'type' ? L(`type.${eq.type}`) : String(eq[k] ?? '')}</dd></div>))}
              </dl>) : <p className="hint">{L('msg.selectPanelOrDevice')}</p>)}
            {tab === 'tab.history' && (item ? (
              <table>
                <thead><tr><th>{L('col.version')}</th><th>{L('col.file')}</th><th>{L('col.state')}</th><th>{L('col.date')}</th><th>{L('col.size')}</th><th>{L('col.comment')}</th><th>{L('col.sha')}</th><th /></tr></thead>
                <tbody>
                  {versions.map((v) => (
                    <tr key={v.id}>
                      <td>v{v.number}</td><td>{v.originalName}</td>
                      <td><select value={stateOf(v)} onChange={(e) => run(api.setState(v.id, e.target.value), refreshVersions)}>
                        {stateKey.map((s) => <option key={s} value={s}>{L(`state.${s}`)}</option>)}</select></td>
                      <td>{new Date(v.createdAt).toLocaleString(locale)}</td><td>{fmtSize(v.sizeBytes)}</td><td>{v.comment}</td>
                      <td title={v.sha256}><code>{v.sha256.slice(0, 12)}…</code></td>
                      <td><a href={api.downloadUrl(v.id)}>{L('tb.download')}</a></td>
                    </tr>))}
                </tbody>
              </table>) : <p className="hint">{L('msg.selectItem')}</p>)}
            {(tab === 'tab.documents' || tab === 'tab.audit') && <p className="hint">{L('msg.later')}</p>}
          </div>
        </section>
      </div>
      <footer className="status">{status || L('status.ready')} <span className="drop">{L('msg.dropHere')}</span></footer>
      {dlg && <Dialog title={dlg.title} fields={dlg.fields} locale={locale} onCancel={() => setDlg(null)} onSubmit={dlg.onSubmit} />}
    </div>
  );
}
