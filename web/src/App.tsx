import { lazy, Suspense, useCallback, useEffect, useState } from 'react';
import { api, HttpError, RESUMABLE_THRESHOLD, uploadResumable, type AuditRow, type Equipment, type Item, type Me, type TreeClient, type Version } from './api';
import { Login } from './Login';
import { Users } from './Users';
import { Backups } from './Backups';
import { Menu, MenuItem, MenuSep } from './Menu';
import { errorText } from './errors';
import { Connection } from './Connection';
import { Pack } from './Pack';
import { Audit } from './Audit';
import { Overview } from './Overview';
import { Compliance } from './Compliance';
import { Scan } from './Scan';
import { flush, idbStore } from './offlineQueue';

// The documentation (the whole wiki and its screenshots) is a separate chunk, loaded when it is first opened.
const Docs = lazy(() => import('./Docs').then((m) => ({ default: m.Docs })));
import { ImportDevices } from './ImportDevices';
import { Labels } from './Labels';
import { TwoFactor } from './TwoFactor';
import { Account } from './Account';
import { Conflicts } from './Conflicts';
import { DiffView } from './DiffView';
import { Handover } from './Handover';
import { Notifications } from './Notifications';
import { VersionComments } from './VersionComments';
import { Documents } from './Documents';
import { ManifestView } from './ManifestView';
import { Dialog, type Field } from './Dialog';
import { DeviceWizard } from './DeviceWizard';
import { Children } from './Children';
import { Update } from './Update';
import { detectLocale, locales, t, type Locale } from './i18n';

const tabs = ['tab.details', 'tab.history', 'tab.documents', 'tab.audit'] as const;
const stateKey = ['draft', 'validated', 'production', 'inreview']; // order of the server's numeric values
const stateOrder = ['draft', 'inreview', 'validated', 'production'];
type Sel = { kind: 'client' | 'site' | 'panel' | 'equipment'; id: string; clientId?: string; siteId?: string; panelId?: string };
type Dlg = { title: string; fields: Field[]; initial?: Record<string, string>; onSubmit: (v: Record<string, string>, f?: File) => Promise<void> } | null;

const fmtSize = (n: number) => (n > 1048576 ? `${(n / 1048576).toFixed(1)} MB` : n > 1024 ? `${(n / 1024).toFixed(1)} KB` : `${n} B`);
const stateOf = (v: Version) => (typeof v.state === 'number' ? stateKey[v.state] : String(v.state).toLowerCase());

export function App() {
  const [locale, setLocale] = useState<Locale>(() => detectLocale(navigator.language));
  const L = (k: string) => t(k, locale);
  // Built-in device types are translated; a custom type is shown as written.
  const typeLabel = (k: string) => { const s = L(`type.${k}`); return s === `type.${k}` ? k : s; };
  const [tree, setTree] = useState<TreeClient[]>([]);
  const [sel, setSel] = useState<Sel | null>(null);
  const [eq, setEq] = useState<Equipment | null>(null);
  const [items, setItems] = useState<Item[]>([]);
  const [item, setItem] = useState<Item | null>(null);
  const [versions, setVersions] = useState<Version[]>([]);
  const [tab, setTab] = useState<(typeof tabs)[number]>('tab.details');
  const [dlg, setDlg] = useState<Dlg>(null);
  const [wizard, setWizard] = useState<{ edit: boolean; initial?: Record<string, string>; ipClashes?: (ip: string) => Promise<string[]>; onSubmit: (v: Record<string, string>) => Promise<void> } | null>(null);
  const [status, setStatus] = useState('');
  const [me, setMe] = useState<Me | null | undefined>(undefined);
  const [showUsers, setShowUsers] = useState(false);
  const [showBackups, setShowBackups] = useState(false);
  const [showAbout, setShowAbout] = useState(false);
  const [showUpdate, setShowUpdate] = useState(false);
  const [filter, setFilter] = useState('');
  const [appVersion, setAppVersion] = useState('');
  const [edition, setEdition] = useState('');
  const [showConn, setShowConn] = useState(false);
  const [showPack, setShowPack] = useState(false);
  const [showAudit, setShowAudit] = useState(false);
  const [showOverview, setShowOverview] = useState(false);
  const [showCompliance, setShowCompliance] = useState(false);
  const [showScan, setShowScan] = useState(false);
  const [showDocs, setShowDocs] = useState(false);
  const [showImport, setShowImport] = useState(false);
  const [showLabels, setShowLabels] = useState(false);
  const [showTwoFactor, setShowTwoFactor] = useState(false);
  const [showAccount, setShowAccount] = useState(false);
  const [showConflicts, setShowConflicts] = useState(false);
  const [conflictCount, setConflictCount] = useState(0);
  const [unread, setUnread] = useState(0);
  const [showNotes, setShowNotes] = useState(false);
  const [showHandover, setShowHandover] = useState(false);
  const [commentsFor, setCommentsFor] = useState<Version | null>(null);
  const [diffFrom, setDiffFrom] = useState<string | null>(null);
  const [manifestFor, setManifestFor] = useState<string | null>(null);
  const [audit, setAudit] = useState<AuditRow[]>([]);
  const [dark, setDark] = useState(() => matchMedia('(prefers-color-scheme: dark)').matches);

  useEffect(() => { api.me().then(setMe).catch(() => setMe(null)); }, []);
  useEffect(() => { fetch('/api/version').then((r) => r.json()).then((v) => { setAppVersion(String(v.version ?? '')); setEdition(String(v.edition ?? '')); }).catch(() => undefined); }, []);
  const expired = (e: unknown) => { if (e instanceof HttpError && e.status === 401) { setMe(null); return true; } return false; };

  const loadTree = useCallback(() => me ? api.tree().then(setTree).catch((e) => { if (!expired(e)) setStatus(`${L('msg.error')}: ${e.message}`); }) : Promise.resolve(), [me]); // eslint-disable-line react-hooks/exhaustive-deps
  useEffect(() => { loadTree(); }, [loadTree]);
  // A scanned label opens /?device=<id>: select that device as soon as the tree is there.
  const openDevice = useCallback((id: string) => {
    for (const c of tree) for (const st of c.sites) for (const p of st.panels) for (const e of p.equipment)
      if (e.id === id) { setSel({ kind: 'equipment', id, clientId: c.id, siteId: st.id, panelId: p.id }); return true; }
    return false;
  }, [tree]);
  useEffect(() => {
    const id = new URLSearchParams(location.search).get('device');
    if (!id || tree.length === 0) return;
    if (openDevice(id)) history.replaceState(null, '', location.pathname);
  }, [tree, openDevice]);
  // Photos taken without a network wait in the browser; they are sent when the server answers again.
  useEffect(() => {
    if (!me) return;
    const go = () => { flush(idbStore).then((r) => { if (r.sent > 0) setStatus(L('att.sent').replace('{n}', String(r.sent))); }).catch(() => undefined); };
    go();
    window.addEventListener('online', go);
    return () => window.removeEventListener('online', go);
  }, [me]); // eslint-disable-line react-hooks/exhaustive-deps
  useEffect(() => { document.documentElement.dataset.theme = dark ? 'dark' : 'light'; }, [dark]);

  useEffect(() => {
    setItem(null); setVersions([]);
    if (sel?.kind === 'equipment') {
      api.equipment(sel.id).then(setEq);
      // Open the first file straight away, and show its versions: that is what most people come for.
      api.items(sel.id).then((list) => { setItems(list); if (list.length) { setItem(list[0]); setTab((t) => (t === 'tab.details' ? 'tab.history' : t)); } });
    } else { setEq(null); setItems([]); }
  }, [sel]);
  useEffect(() => { if (item) api.versions(item.id).then(setVersions); else setVersions([]); }, [item]);
  useEffect(() => { if (item && tab === 'tab.audit') api.itemAudit(item.id).then(setAudit).catch(() => setAudit([])); }, [item, tab, versions]);

  const run = async (p: Promise<unknown>, after?: () => void) => {
    try { await p; after?.(); } catch (e) { if (e instanceof HttpError && e.code === 'offline_expired') setStatus(L('msg.offlineExpired')); else if (!expired(e)) { setStatus(`${L('msg.error')}: ${errorText(e, locale)}`); } }
  };
  const refreshItems = () => sel && api.items(sel.id).then(setItems);
  const countConflicts = useCallback(() => { if (me) Promise.all([api.conflicts(), api.metaConflicts()]).then(([c, m]) => setConflictCount(c.length + m.length)).catch(() => setConflictCount(0)); }, [me]);
  useEffect(() => { countConflicts(); }, [countConflicts]);
  const countUnread = useCallback(() => { if (me) api.notices().then((n) => setUnread(n.filter((x) => !x.readAt).length)).catch(() => setUnread(0)); }, [me]);
  useEffect(() => { countUnread(); const t = setInterval(countUnread, 60000); return () => clearInterval(t); }, [countUnread]);
  const refreshAfterSync = async () => { await loadTree(); await refreshItems(); await reloadItem(); countConflicts(); };
  const refreshVersions = () => item && api.versions(item.id).then(setVersions);

  const open = (d: NonNullable<Dlg>) => setDlg({ ...d, onSubmit: async (v, f) => { await d.onSubmit(v, f); setDlg(null); } });
  const nameField: Field = { key: 'name', label: L('dlg.name'), required: true };
  const reasonField: Field = { key: 'reason', label: L('dlg.reason'), required: true };

  const newClient = () => open({ title: L('dlg.newClient'), fields: [nameField], onSubmit: async (v) => { await api.createClient(v.name); await loadTree(); } });
  const needSel = (kinds: Sel['kind'][]) => { if (!sel || !kinds.includes(sel.kind)) { setStatus(L('msg.needParent')); return false; } return true; };
  const newSite = () => needSel(['client', 'site', 'panel', 'equipment']) && open({ title: L('dlg.newSite'), fields: [nameField], onSubmit: async (v) => { await api.createSite(sel!.clientId ?? sel!.id, v.name); await loadTree(); } });
  const newPanel = () => needSel(['site', 'panel', 'equipment']) && open({ title: L('dlg.newPanel'), fields: [nameField], onSubmit: async (v) => { await api.createPanel(sel!.siteId ?? sel!.id, v.name); await loadTree(); } });
  const toBody = (v: Record<string, string>) => {
    const body: Record<string, unknown> = { ...v };
    body.vlan = v.vlan ? Number(v.vlan) : null;
    for (const k of Object.keys(body)) if (body[k] === '') body[k] = null;
    return body;
  };
  const newEquipment = () => needSel(['panel', 'equipment']) && setWizard({ edit: false, ipClashes: (ip) => api.ipCheck(sel!.panelId ?? sel!.id, ip).then((r) => r.map((x) => x.name)), onSubmit: async (v) => { await api.createEquipment(sel!.panelId ?? sel!.id, toBody(v)); await loadTree(); setWizard(null); } });
  const nameInTree = (s: Sel): string => {
    for (const c of tree) {
      if (s.kind === 'client' && c.id === s.id) return c.name;
      for (const st of c.sites) {
        if (s.kind === 'site' && st.id === s.id) return st.name;
        for (const p of st.panels) {
          if (s.kind === 'panel' && p.id === s.id) return p.name;
          for (const e of p.equipment) if (s.kind === 'equipment' && e.id === s.id) return e.name;
        }
      }
    }
    return '';
  };
  const edit = () => {
    if (item) { open({ title: L('dlg.editItem'), fields: [nameField, reasonField], initial: { name: item.name }, onSubmit: async (v) => { await api.editItem(item.id, v.name, v.reason); await reloadItem(); setStatus(L('msg.saved')); } }); return; }
    if (!sel) { setStatus(L('msg.needParent')); return; }
    const done = async (v?: unknown) => { void v; await loadTree(); setStatus(L('msg.saved')); };
    if (sel.kind === 'client') open({ title: L('dlg.editClient'), fields: [nameField, reasonField], initial: { name: nameInTree(sel) }, onSubmit: async (v) => { await api.editClient(sel.id, v.name, v.reason); await done(); } });
    else if (sel.kind === 'site') open({ title: L('dlg.editSite'), fields: [nameField, reasonField], initial: { name: nameInTree(sel) }, onSubmit: async (v) => { await api.editSite(sel.id, v.name, v.reason); await done(); } });
    else if (sel.kind === 'panel') open({ title: L('dlg.editPanel'), fields: [nameField, reasonField], initial: { name: nameInTree(sel) }, onSubmit: async (v) => { await api.editPanel(sel.id, v.name, v.reason); await done(); } });
    else if (eq) {
      const keys = ['manufacturer', 'model', 'catalogNumber', 'serialNumber', 'firmware', 'ipAddress', 'subnetMask', 'gateway', 'vlan', 'requiredSoftware', 'requiredSoftwareVersion', 'notes'];
      setWizard({
        edit: true,
        ipClashes: (ip) => api.ipCheck(sel.panelId ?? '', ip, eq.id).then((r) => r.map((x) => x.name)),
        initial: Object.fromEntries([['name', eq.name], ['type', eq.type], ...keys.map((k) => [k, String((eq as unknown as Record<string, unknown>)[k] ?? '')])]),
        onSubmit: async (v) => { await api.editEquipment(sel.id, toBody(v)); await loadTree(); setEq(await api.equipment(sel.id)); setStatus(L('msg.saved')); setWizard(null); },
      });
    }
  };
  const remove = () => {
    const target = item ? { kind: 'item' as const, id: item.id, name: item.name } : sel ? { kind: sel.kind, id: sel.id, name: nameInTree(sel) } : null;
    if (!target) { setStatus(L('msg.needParent')); return; }
    open({
      title: L('msg.confirmDelete').replace('{name}', target.name), fields: [reasonField],
      onSubmit: async (v) => {
        try { await api.deleteNode(target.kind, target.id, v.reason); } catch (e) { if (e instanceof HttpError && e.code === 'locked') throw new Error(L('msg.deleteLocked')); throw e; }
        if (target.kind === 'item') { setItem(null); await refreshItems(); } else { setSel(null); await loadTree(); }
        setDlg(null);
      },
    });
  };
  const newItem = () => needSel(['equipment']) && open({
    title: L('dlg.newItem'),
    fields: [nameField, { key: 'kind', label: L('dlg.kind'), type: 'select', options: ['file', 'folder'], optionLabel: (o) => L(`kind.${o}`) }],
    onSubmit: async (v) => { const created = await api.createItem(sel!.id, v.name, v.kind ?? 'file'); await reloadItem(created.id); setTab((t) => (t === 'tab.details' ? 'tab.history' : t)); },
  });
  const doUpload = async (target: Item, file: File, comment: string) => {
    try {
      if (file.size >= RESUMABLE_THRESHOLD) {
        await uploadResumable(target.id, file, comment, {
          onProgress: (sent, total, resumedAt) => {
            const pct = Math.floor((sent / total) * 100);
            setStatus(L(resumedAt !== undefined && sent === resumedAt ? 'up.resumed' : 'up.progress').replace('{name}', file.name).replace('{pct}', String(pct)));
          },
          onRetry: () => setStatus(L('up.retry')),
        });
      } else await api.upload(target.id, file, comment);
      setStatus(L('up.done'));
    } catch (e) {
      if (expired(e)) return;
      const err = e as HttpError;
      let text = err.message;
      try { const j = JSON.parse(err.message); text = j.message ?? j.code ?? text; if (j.code === 'unsafe_archive') text = L('up.unsafe').replace('{msg}', j.message); if (j.code === 'hash_mismatch') text = L('up.hash'); } catch { /* plain text */ }
      setStatus(`${L('msg.error')}: ${text}${file.size >= RESUMABLE_THRESHOLD && err.status === undefined ? ' ' + L('up.failed') : ''}`);
    }
    await api.versions(target.id).then(setVersions); await reloadItem(target.id);
  };
  // Upload works from a selected device: with an item selected it adds a version to it; otherwise the file goes to the item of the
  // same name (a new version) or to a new item named after the file.
  const upload = (dropped?: File) => {
    if (sel?.kind !== 'equipment') { setStatus(L('msg.uploadNeedsDevice')); return; }
    const equipmentId = sel.id;
    const chosen = item;
    const fields: Field[] = [...(dropped ? [] : [{ key: 'file', label: L('dlg.file'), type: 'file' as const }]), { key: 'comment', label: L('dlg.comment'), required: true }];
    open({ title: L('dlg.upload'), fields, onSubmit: async (v, f) => {
      const file = dropped ?? f; if (!file) return;
      if (!v.comment?.trim()) throw new Error(L('msg.commentRequired'));
      let target = chosen;
      if (!target) {
        target = items.find((i) => i.name.toLowerCase() === file.name.toLowerCase()) ?? null;
        if (!target) {
          const created = await api.createItem(equipmentId, file.name, 'file');
          const list = await api.items(equipmentId); setItems(list);
          target = list.find((i) => i.id === created.id) ?? null;
          if (!target) return;
          setItem(target);
          setStatus(L('up.created').replace('{name}', file.name));
        } else setItem(target);
      }
      void doUpload(target, file, v.comment); // runs in the background so the window stays usable
    } });
  };
  const canWrite = me?.role !== 'ReadOnly';
  const canApprove = me?.role === 'Admin' || me?.role === 'Engineering';
  const lockedByMe = !!item && item.lockedByUserId === me?.id;
  const lockedByOther = !!item?.lockedByUserId && !lockedByMe;
  const canUpload = canWrite && sel?.kind === 'equipment' && !lockedByOther;
  const reloadItem = async (id?: string) => { if (!sel) return; const list = await api.items(sel.id); setItems(list); setItem(list.find((i) => i.id === (id ?? item?.id)) ?? null); };
  const checkOut = () => item && run(api.checkOut(item.id), async () => { await reloadItem(); setStatus(L('msg.checkedOut')); });
  const undoCheckOut = () => item && run(api.undoCheckOut(item.id), reloadItem);
  const forceUnlock = () => item && open({ title: L('msg.confirmForce'), fields: [reasonField], onSubmit: async (v) => { await api.forceUnlock(item.id, v.reason); await reloadItem(); setDlg(null); } });
  const lockText = (i: Item) => !i.lockedByUserId ? '' : `🔒 ${i.lockedByUserId === me?.id ? L('lock.you') : L('lock.by').replace('{name}', i.lockedByName ?? '')}${i.lockConfirmed === false ? ' ' + L('lock.unconfirmed') : ''}`;
  const changeState = (v: Version, to: string) => open({
    title: L('dlg.stateChange').replace('{from}', L(`state.${stateOf(v)}`)).replace('{to}', L(`state.${to}`)), fields: [reasonField],
    onSubmit: async (f) => {
      try { await api.setState(v.id, to, f.reason); } catch (x) { if (x instanceof HttpError && x.code === 'invalid_transition') throw new Error(L('msg.invalidTransition')); throw x; }
      setDlg(null); await refreshVersions(); countUnread();
    },
  });
  const restoreSheet = (v: Version) => open({
    title: L('rs.title').replace('{v}', String(v.number)), fields: [reasonField],
    onSubmit: async (f) => { const url = await api.restoreSheet(v.id, f.reason, locale); window.open(url, '_blank'); setDlg(null); },
  });
  const setReference = (v: Version) => open({
    title: L('ref.title').replace('{v}', String(v.number)), fields: [reasonField],
    onSubmit: async (f) => { await api.setReference(item!.id, v.id, f.reason); setDlg(null); await reloadItem(); },
  });
  const download = () => { const v = versions[0]; if (v) location.href = api.downloadUrl(v.id); };

  // Filter box above the tree: keeps the nodes whose name matches, with their parents; a matching parent keeps all its children.
  const q = filter.trim().toLowerCase();
  const has = (n: string) => n.toLowerCase().includes(q);
  const shownTree: TreeClient[] = !q ? tree : tree.flatMap((c) => {
    const sites = c.sites.flatMap((st) => {
      const panels = st.panels.flatMap((p) => {
        const eq = p.equipment.filter((e) => has(c.name) || has(st.name) || has(p.name) || has(e.name));
        return eq.length || has(c.name) || has(st.name) || has(p.name) ? [{ ...p, equipment: eq }] : [];
      });
      return panels.length || has(c.name) || has(st.name) ? [{ ...st, panels }] : [];
    });
    return sites.length || has(c.name) ? [{ ...c, sites }] : [];
  });
  const select = (s: Sel) => () => setSel(s);
  /** The one creation action that makes sense for the current selection: a child of what is selected. */
  const createNext: { label: string; run: () => void } | null =
    !sel ? { label: 'tb.newClient', run: newClient }
    : sel.kind === 'client' ? { label: 'tb.newSite', run: newSite }
    : sel.kind === 'site' ? { label: 'tb.newPanel', run: newPanel }
    : sel.kind === 'panel' ? { label: 'tb.newEquipment', run: newEquipment }
    : { label: 'tb.newItem', run: newItem };
  const cls = (k: string, id: string) => (sel?.kind === k && sel.id === id ? 'sel' : '');

  if (me === undefined) return null;
  if (me === null) return <Login locale={locale} onDone={setMe} />;

  return (
    <div className="shell" onDragOver={(e) => e.preventDefault()} onDrop={(e) => { e.preventDefault(); const f = e.dataTransfer.files[0]; if (f) upload(f); }}>
      <nav className="menubar">
        <Menu label={L('menu.file')}>
          <MenuItem onClick={newClient} disabled={!canWrite}>{L('tb.newClient')}</MenuItem>
          <MenuItem onClick={newSite} disabled={!canWrite}>{L('tb.newSite')}</MenuItem>
          <MenuItem onClick={newPanel} disabled={!canWrite}>{L('tb.newPanel')}</MenuItem>
          <MenuItem onClick={newEquipment} disabled={!canWrite}>{L('tb.newEquipment')}</MenuItem>
          <MenuItem onClick={newItem} disabled={!canWrite}>{L('tb.newItem')}</MenuItem>
          <MenuSep />
          <MenuItem onClick={() => upload()} disabled={!canUpload}>{L('tb.upload')}</MenuItem>
          <MenuItem onClick={download} disabled={!versions.length}>{L('tb.download')}</MenuItem>
          <MenuSep />
          <MenuItem onClick={() => setShowImport(true)} disabled={!canWrite || !sel?.panelId && sel?.kind !== 'panel'}>{L('im.tool')}</MenuItem>
          <MenuItem onClick={() => setShowLabels(true)} disabled={!sel?.panelId && sel?.kind !== 'panel'}>{L('lb.tool')}</MenuItem>
          <MenuItem onClick={() => sel?.kind === 'equipment' && window.open(api.reportUrl(sel.id, locale), '_blank', 'noopener')} disabled={sel?.kind !== 'equipment'}>{L('rp.tool')}</MenuItem>
          <MenuSep />
          <MenuItem onClick={() => setShowPack(true)}>{L('pk.tool')}</MenuItem>
          {me?.role === 'Admin' && <MenuItem onClick={() => setShowBackups(true)}>{L('bk.tool')}</MenuItem>}
        </Menu>
        <Menu label={L('menu.edit')}>
          <MenuItem onClick={checkOut} disabled={!item || !canWrite || !!item.lockedByUserId}>{L('tb.checkOut')}</MenuItem>
          <MenuItem onClick={undoCheckOut} disabled={!lockedByMe}>{L('tb.undoCheckOut')}</MenuItem>
          {me?.role === 'Admin' && <MenuItem onClick={forceUnlock} disabled={!item?.lockedByUserId}>{L('tb.forceUnlock')}</MenuItem>}
          <MenuSep />
          <MenuItem onClick={edit} disabled={!canWrite || (!item && !sel)}>{L('tb.edit')}</MenuItem>
          <MenuItem onClick={remove} disabled={!canApprove || (!item && !sel)}>{L('tb.delete')}</MenuItem>
          <MenuItem onClick={() => setShowHandover(true)} disabled={!canWrite || sel?.kind !== 'equipment'}>{L('ho.tool')}</MenuItem>
        </Menu>
        <Menu label={L('menu.view')}>
          <MenuItem onClick={() => run(Promise.all([loadTree(), sel?.kind === 'equipment' ? reloadItem() : undefined]))}>{L('tb.refresh')}</MenuItem>
          <MenuItem onClick={() => setDark(!dark)}>{L('menu.theme')}</MenuItem>
        </Menu>
        <Menu label={L('menu.tools')}>
          <MenuItem onClick={() => setShowOverview(true)}>{L('ov.tool')}</MenuItem>
          <MenuItem onClick={() => setShowCompliance(true)}>{L('cp.tool')}</MenuItem>
          <MenuItem onClick={() => setShowScan(true)}>{L('sc.tool')}</MenuItem>
          <MenuItem onClick={() => setShowNotes(true)}>{L('nt.tool')}{unread > 0 ? ` (${unread})` : ''}</MenuItem>
          <MenuItem onClick={() => setShowConflicts(true)}>{L('cf.tool')}{conflictCount > 0 ? ` (${conflictCount})` : ''}</MenuItem>
          {me?.role === 'Admin' && <MenuSep />}
          {me?.role === 'Admin' && <MenuItem onClick={() => setShowUsers(true)}>{L('tb.users')}</MenuItem>}
          {me?.role === 'Admin' && <MenuItem onClick={() => setShowAudit(true)}>{L('au.tool')}</MenuItem>}
          {me?.role === 'Admin' && edition === 'local' && <MenuItem onClick={() => setShowConn(true)}>{L('cx.tool')}</MenuItem>}
        </Menu>
        <Menu label={L('menu.help')}>
          <MenuItem onClick={() => setShowDocs(true)}>{L('help.docs')}</MenuItem>
          {me?.role === 'Admin' && <MenuItem onClick={() => setShowUpdate(true)}>{L('upd.menu')}</MenuItem>}
          <MenuItem onClick={() => setShowAbout(true)}>{L('help.about')}</MenuItem>
        </Menu>
        <span className="who" />
        <button className="link" onClick={() => setShowNotes(true)}>{L('nt.tool')}{unread > 0 ? ` (${unread})` : ''}</button>
        {conflictCount > 0 && <button className="link" onClick={() => setShowConflicts(true)}>{L('cf.tool')} ({conflictCount})</button>}
        <Menu label={`${me?.displayName ?? ''} · ${me ? L(`role.${me.role}`) : ''}`} className="user">
          <MenuItem onClick={() => setShowAccount(true)}>{L('pw.tool')}</MenuItem>
          <MenuItem onClick={() => setShowTwoFactor(true)}>{L('tf.tool')}</MenuItem>
          <MenuSep />
          <MenuItem onClick={() => run(api.logout(), () => { setMe(null); setTree([]); setSel(null); })}>{L('auth.signOut')}</MenuItem>
        </Menu>
        <button className="link" onClick={() => setDark(!dark)} aria-label="theme">{dark ? '☀' : '☾'}</button>
        <select aria-label={L('lang.label')} value={locale} onChange={(e) => setLocale(e.target.value as Locale)}>
          {locales.map((l) => <option key={l} value={l}>{l}</option>)}
        </select>
      </nav>
      <div className="toolbar">
        {canWrite && createNext && <button className="primary" onClick={createNext.run}>+ {L(createNext.label)}</button>}
        {sel?.kind === 'equipment' && <>
          <span className="sep" />
          <button onClick={checkOut} disabled={!item || !canWrite || !!item.lockedByUserId}>{L('tb.checkOut')}</button>
          <button onClick={() => upload()} disabled={!canUpload}>{lockedByMe ? L('tb.checkIn') : L('tb.upload')}</button>
          {lockedByMe && <button onClick={undoCheckOut}>{L('tb.undoCheckOut')}</button>}
          <button onClick={download} disabled={!versions.length}>{L('tb.download')}</button>
        </>}
        {sel && <>
          <span className="sep" />
          <button onClick={edit} disabled={!canWrite || (!item && !sel)}>{L('tb.edit')}</button>
          <button onClick={remove} disabled={!canApprove || (!item && !sel)}>{L('tb.delete')}</button>
          {sel.kind === 'equipment' && <button onClick={() => setShowHandover(true)} disabled={!canWrite}>{L('ho.tool')}</button>}
        </>}
        <button onClick={() => run(Promise.all([loadTree(), sel?.kind === 'equipment' ? reloadItem() : undefined]))}>{L('tb.refresh')}</button>
      </div>
      <div className="main">
        <aside className="tree">
          <strong>{L('tree.title')}</strong>
          <input className="treefilter" type="search" value={filter} onChange={(e) => setFilter(e.target.value)} placeholder={L('tree.filter')} aria-label={L('tree.filter')} />
          {!tree.length && <p className="hint">{L('msg.firstCustomer')}</p>}
          <ul>
            {shownTree.map((c) => (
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
                            <div className={cls('equipment', e.id)} onClick={select({ kind: 'equipment', id: e.id, clientId: c.id, siteId: s.id, panelId: p.id })} onDoubleClick={() => setTab('tab.details')}>▫ {e.name} <small>({typeLabel(e.type)})</small></div>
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
            {sel?.kind !== 'equipment' ? <Children tree={tree} sel={sel} L={L} typeLabel={typeLabel} onOpen={(x) => setSel(x)} /> : (
              <table>
                <thead><tr><th>{L('col.name')}</th><th>{L('col.version')}</th><th>{L('col.lock')}</th></tr></thead>
                <tbody>
                  {items.map((i) => (
                    <tr key={i.id} className={item?.id === i.id ? 'sel' : ''} onClick={() => setItem(i)}>
                      <td>{i.name}{i.referenceVersionId && i.referenceVersionId !== i.currentVersionId && <span className="badge st-stale" title={L('ref.hint')}> ⚠ {L('ref.out')}</span>}</td><td>{i.id === item?.id && versions[0] ? `v${versions[0].number}` : ''}</td><td>{lockText(i)}</td>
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
                {(['type', 'manufacturer', 'model', 'catalogNumber', 'serialNumber', 'firmware', 'ipAddress', 'subnetMask', 'gateway', 'vlan', 'requiredSoftware', 'requiredSoftwareVersion', 'notes'] as const).filter((k) => k === 'type' || String(eq[k] ?? '').trim() !== '').map((k) => (
                  <div key={k}><dt>{L(k === 'type' ? 'dlg.type' : `f.${k}`)}</dt><dd>{k === 'type' ? typeLabel(eq.type) : String(eq[k] ?? '')}</dd></div>))}
                {canWrite && !eq.manufacturer && !eq.model && !eq.ipAddress && <p className="hint">{L('dt.fill')}</p>}
              </dl>) : <p className="hint">{L('msg.selectPanelOrDevice')}</p>)}
            {tab === 'tab.history' && (item && !versions.length ? <p className="hint">{L('msg.noVersions')}</p> : item ? (
              <table>
                <thead><tr><th>{L('col.version')}</th><th>{L('col.file')}</th><th>{L('col.state')}</th><th>{L('col.author')}</th><th>{L('col.date')}</th><th>{L('col.size')}</th><th>{L('col.comment')}</th><th>{L('col.sha')}</th><th /></tr></thead>
                <tbody>
                  {versions.map((v) => (
                    <tr key={v.id}>
                      <td>v{v.number}{item?.referenceVersionId === v.id && <span title={L('ref.hint')}> ★ {L('ref.is')}</span>}</td><td>{v.originalName}</td>
                      <td><select value={stateOf(v)} disabled={!canWrite} onChange={(e) => changeState(v, e.target.value)}>
                        {stateOrder.map((s) => <option key={s} value={s} disabled={s !== stateOf(v) && (s === 'draft' || s === 'inreview' ? !canWrite : !canApprove)}>{L(`state.${s}`)}</option>)}</select></td>
                      <td>{v.authorName ?? ''}</td><td>{new Date(v.createdAt).toLocaleString(locale)}</td><td>{fmtSize(v.sizeBytes)}</td><td>{v.comment}</td>
                      <td title={v.sha256}><code>{v.sha256.slice(0, 12)}…</code></td>
                      <td><a href={api.downloadUrl(v.id)}>{L('tb.download')}</a> · <button className="link" onClick={() => setCommentsFor(v)}>{L('vs.comments')}</button>{canApprove && item && item.referenceVersionId !== v.id && <> · <button className="link" onClick={() => setReference(v)}>{L('ref.set')}</button></>}{canWrite && <> · <button className="link" onClick={() => restoreSheet(v)}>{L('rs.link')}</button></>}{versions.length > 1 && <> · <button className="link" onClick={() => setDiffFrom(v.id)}>{L('cmp.pick')}</button></>}{v.manifestJson && <> · <button className="link" onClick={() => setManifestFor(v.id)}>{L('mf.view')}</button></>}</td>
                    </tr>))}
                </tbody>
              </table>) : <p className="hint">{L('msg.selectItem')}</p>)}
            {tab === 'tab.documents' && <Documents equipmentId={sel?.kind === 'equipment' ? sel.id : null} locale={locale} canWrite={canWrite} linkable={item ? versions.map((v) => ({ id: v.id, label: `${item.name} v${v.number}` })) : []} onError={(m) => setStatus(`${L('msg.error')}: ${m}`)} />}
            {tab === 'tab.audit' && (item ? (
              <table>
                <thead><tr><th>{L('audit.when')}</th><th>{L('audit.who')}</th><th>{L('audit.action')}</th><th>{L('audit.details')}</th></tr></thead>
                <tbody>{audit.map((a) => <tr key={a.seq}><td>{new Date(a.at).toLocaleString(locale)}</td><td>{a.username}</td><td>{a.action}</td><td>{a.details}</td></tr>)}</tbody>
              </table>) : <p className="hint">{L('msg.selectItem')}</p>)}
          </div>
        </section>
      </div>
      <footer className="status">{status || L('status.ready')} <span className="drop">{L('msg.dropHere')}</span></footer>
      {showNotes && <Notifications locale={locale} onClose={() => setShowNotes(false)} onChanged={countUnread} />}
      {showHandover && sel?.kind === 'equipment' && <Handover equipmentId={sel.id} items={items} locale={locale} onClose={() => setShowHandover(false)} onDone={(m) => setStatus(m)} />}
      {commentsFor && <VersionComments versionId={commentsFor.id} number={commentsFor.number} locale={locale} canWrite={canWrite} onClose={() => setCommentsFor(null)} />}
      {diffFrom && <DiffView versions={versions} initialA={diffFrom} locale={locale} onClose={() => setDiffFrom(null)} />}
      {(showAccount || me?.mustChangePassword) && me && <Account locale={locale} forced={!!me.mustChangePassword} onDone={(m) => { setMe(m); setShowAccount(false); void loadTree(); }} onClose={() => setShowAccount(false)} />}
      {showImport && sel && (sel.panelId || sel.kind === 'panel') && <ImportDevices locale={locale} panelId={sel.panelId ?? sel.id} onDone={() => { setShowImport(false); void loadTree(); }} onClose={() => setShowImport(false)} />}
      {showLabels && sel && (sel.panelId || sel.kind === 'panel') && <Labels locale={locale} tree={tree} panelId={sel.panelId ?? sel.id} onClose={() => setShowLabels(false)} />}
      {showTwoFactor && me && <TwoFactor locale={locale} me={me} onChange={setMe} onClose={() => setShowTwoFactor(false)} />}
      {showDocs && <Suspense fallback={null}><Docs locale={locale} onClose={() => setShowDocs(false)} /></Suspense>}
      {showScan && <Scan locale={locale} onDevice={openDevice} onClose={() => setShowScan(false)} />}
      {showCompliance && <Compliance locale={locale} onOpenDevice={(id) => { if (openDevice(id)) setShowCompliance(false); }} onClose={() => setShowCompliance(false)} />}
      {showOverview && <Overview locale={locale} onClose={() => setShowOverview(false)} />}
      {showAudit && <Audit locale={locale} onClose={() => setShowAudit(false)} />}
      {showPack && <Pack locale={locale} onClose={() => setShowPack(false)} onImported={() => { void refreshAfterSync(); }} />}
      {showConn && <Connection locale={locale} onClose={() => setShowConn(false)} onSynced={() => { void refreshAfterSync(); }} />}
      {showConflicts && <Conflicts locale={locale} onClose={() => setShowConflicts(false)} onResolved={() => { void refreshAfterSync(); }} />}
      {showUpdate && <Update locale={locale} current={appVersion} onClose={() => setShowUpdate(false)} />}
      {showAbout && <div className="overlay" role="dialog" aria-label={L('help.about')}><div className="dialog"><h3>RungVault</h3><p>{L('about.text')}</p><p>{L('about.version')} {appVersion}</p><div className="buttons"><button onClick={() => setShowAbout(false)}>{L('about.close')}</button></div></div></div>}
      {showBackups && <Backups locale={locale} onClose={() => setShowBackups(false)} onRestored={() => { setShowBackups(false); setMe(null); setTree([]); setSel(null); }} />}
      {manifestFor && <ManifestView versionId={manifestFor} locale={locale} onClose={() => setManifestFor(null)} />}
      {showUsers && <Users locale={locale} clients={tree} onClose={() => setShowUsers(false)} />}
      {wizard && <DeviceWizard locale={locale} edit={wizard.edit} initial={wizard.initial} ipClashes={wizard.ipClashes} onSubmit={wizard.onSubmit} onCancel={() => setWizard(null)} />}
      {dlg && <Dialog title={dlg.title} fields={dlg.fields} initial={dlg.initial} locale={locale} onCancel={() => setDlg(null)} onSubmit={dlg.onSubmit} />}
    </div>
  );
}
