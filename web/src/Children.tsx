import type { TreeClient } from './api';

type Sel = { kind: 'client' | 'site' | 'panel' | 'equipment'; id: string; clientId?: string; siteId?: string; panelId?: string };

/** What the selected customer, site or panel contains, so the main area is never an empty page. */
export function Children({ tree, sel, L, typeLabel, onOpen }: {
  tree: TreeClient[]; sel: Sel | null; L: (k: string) => string; typeLabel: (k: string) => string;
  onOpen: (s: Sel) => void;
}) {
  const client = tree.find((c) => c.id === sel?.clientId);
  const site = client?.sites.find((x) => x.id === sel?.siteId);
  const panel = site?.panels.find((x) => x.id === sel?.panelId);
  let title = L('ch.none');
  let rows: { key: string; name: string; extra?: string; open: () => void }[] = [];
  if (!sel) rows = tree.map((c) => ({ key: c.id, name: c.name, extra: `${c.sites.length}`, open: () => onOpen({ kind: 'client', id: c.id, clientId: c.id }) }));
  else if (sel.kind === 'client' && client) {
    title = L('ch.client').replace('{name}', client.name);
    rows = client.sites.map((x) => ({ key: x.id, name: x.name, extra: `${x.panels.length}`, open: () => onOpen({ kind: 'site', id: x.id, clientId: client.id, siteId: x.id }) }));
  } else if (sel.kind === 'site' && client && site) {
    title = L('ch.site').replace('{name}', site.name);
    rows = site.panels.map((x) => ({ key: x.id, name: x.name, extra: `${x.equipment.length}`, open: () => onOpen({ kind: 'panel', id: x.id, clientId: client.id, siteId: site.id, panelId: x.id }) }));
  } else if (sel.kind === 'panel' && client && site && panel) {
    title = L('ch.panel').replace('{name}', panel.name);
    rows = panel.equipment.map((e) => ({ key: e.id, name: e.name, extra: typeLabel(e.type), open: () => onOpen({ kind: 'equipment', id: e.id, clientId: client.id, siteId: site.id, panelId: panel.id }) }));
  }
  return (
    <div className="children">
      <h3>{title}</h3>
      {rows.length === 0 ? <p className="hint">{L('ch.empty')}</p> : (
        <ul>{rows.map((r) => <li key={r.key}><button className="link" onClick={r.open}>{r.name}</button>{r.extra && <span className="badge">{r.extra}</span>}</li>)}</ul>
      )}
      <p className="hint">{L('ch.next')}</p>
    </div>
  );
}
