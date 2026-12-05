export interface Equipment {
  id: string; name: string; type: string;
  manufacturer?: string; model?: string; catalogNumber?: string; serialNumber?: string; firmware?: string;
  ipAddress?: string; subnetMask?: string; gateway?: string; vlan?: number | null;
  requiredSoftware?: string; requiredSoftwareVersion?: string; notes?: string;
}
export interface TreeEquipment { id: string; name: string; type: string }
export interface TreePanel { id: string; name: string; equipment: TreeEquipment[] }
export interface TreeSite { id: string; name: string; panels: TreePanel[] }
export interface TreeClient { id: string; name: string; sites: TreeSite[] }
export interface Item { id: string; name: string; currentVersionId?: string | null }
export interface Version {
  id: string; number: number; comment: string; sha256: string; sizeBytes: number;
  originalName: string; state: number | string; createdAt: string;
}

async function ok<T>(r: Response): Promise<T> {
  if (!r.ok) throw new Error((await r.text()) || r.statusText);
  return r.status === 204 ? (undefined as T) : r.json();
}
const json = (body: unknown): RequestInit => ({ method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) });

export const api = {
  tree: () => fetch('/api/tree').then(ok<TreeClient[]>),
  equipment: (id: string) => fetch(`/api/equipment/${id}`).then(ok<Equipment>),
  items: (eq: string) => fetch(`/api/equipment/${eq}/items`).then(ok<Item[]>),
  versions: (item: string) => fetch(`/api/items/${item}/versions`).then(ok<Version[]>),
  createClient: (name: string) => fetch('/api/clients', json({ name })).then(ok<{ id: string }>),
  createSite: (client: string, name: string) => fetch(`/api/clients/${client}/sites`, json({ name })).then(ok<{ id: string }>),
  createPanel: (site: string, name: string) => fetch(`/api/sites/${site}/panels`, json({ name })).then(ok<{ id: string }>),
  createEquipment: (panel: string, body: Record<string, unknown>) => fetch(`/api/panels/${panel}/equipment`, json(body)).then(ok<{ id: string }>),
  createItem: (eq: string, name: string) => fetch(`/api/equipment/${eq}/items`, json({ name })).then(ok<{ id: string }>),
  upload: (item: string, file: File, comment: string) =>
    fetch(`/api/items/${item}/versions`, {
      method: 'POST',
      headers: { 'X-File-Name': encodeURIComponent(file.name), 'X-Comment': encodeURIComponent(comment), 'X-Operation-Id': crypto.randomUUID() },
      body: file,
    }).then(ok<Version>),
  setState: (version: string, state: string) => fetch(`/api/versions/${version}/state`, json({ state })).then(ok<void>),
  downloadUrl: (version: string) => `/api/versions/${version}/download`,
};
