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
export interface Item {
  id: string; name: string; currentVersionId?: string | null;
  lockedByUserId?: string | null; lockedByName?: string | null; lockedAt?: string | null; lockConfirmed?: boolean;
}
export interface Me { id: string; username: string; displayName: string; role: 'Admin' | 'Engineering' | 'Technician' | 'ReadOnly' }
export interface UserRow extends Me { isActive: boolean; clientIds: string[]; email?: string }
export interface AuditRow { seq: number; at: string; username: string; action: string; details?: string }
export interface BackupInfo { name: string; size: number; createdAt: string; encrypted: boolean }
export interface BackupSummary { createdAt: string; sourceProvider: string; totalRows: number; blobCount: number; blobBytes: number }
export class HttpError extends Error { constructor(public status: number, msg: string, public code?: string) { super(msg); } }
export interface Version {
  id: string; number: number; comment: string; sha256: string; sizeBytes: number;
  originalName: string; state: number | string; createdAt: string;
}

async function ok<T>(r: Response): Promise<T> {
  if (!r.ok) {
    const text = (await r.text()) || r.statusText;
    let code: string | undefined;
    try { code = JSON.parse(text).code; } catch { /* plain text error */ }
    throw new HttpError(r.status, text, code);
  }
  return r.status === 204 ? (undefined as T) : r.json();
}
const json = (body: unknown): RequestInit => ({ method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) });

const post = (url: string) => fetch(url, { method: 'POST' }).then(ok<void>);

export const api = {
  backups: () => fetch('/api/backups').then(ok<BackupInfo[]>),
  createBackup: (password: string | null) => fetch('/api/backups', json({ password })).then(ok<BackupInfo>),
  uploadBackup: (file: File) => fetch('/api/backups/upload', { method: 'POST', body: file }).then(ok<BackupInfo>),
  inspectBackup: (name: string, password: string | null) => fetch(`/api/backups/${name}/inspect`, json({ password })).then(ok<BackupSummary>),
  restoreBackup: (name: string, password: string | null, confirm: string) =>
    fetch(`/api/backups/${name}/restore`, json({ password, confirm })).then(ok<{ safetyCopy: BackupInfo }>),
  backupDownloadUrl: (name: string) => `/api/backups/${name}/download`,
  me: () => fetch('/api/me').then(ok<Me>),
  needsSetup: () => fetch('/api/setup').then(ok<{ needsSetup: boolean }>),
  setup: (username: string, displayName: string, password: string) => fetch('/api/setup', json({ username, displayName, password })).then(ok<Me>),
  login: (username: string, password: string) => fetch('/api/login', json({ username, password })).then(ok<Me>),
  logout: () => post('/api/logout'),
  users: () => fetch('/api/users').then(ok<UserRow[]>),
  createUser: (b: Record<string, unknown>) => fetch('/api/users', json(b)).then(ok<Me>),
  setAccess: (id: string, clientIds: string[]) => fetch(`/api/users/${id}/access`, json({ clientIds })).then(ok<void>),
  setActive: (id: string, active: boolean) => fetch(`/api/users/${id}/active`, json({ active })).then(ok<void>),
  itemAudit: (item: string) => fetch(`/api/items/${item}/audit`).then(ok<AuditRow[]>),
  checkOut: (item: string) => post(`/api/items/${item}/checkout`),
  undoCheckOut: (item: string) => post(`/api/items/${item}/undo-checkout`),
  forceUnlock: (item: string) => post(`/api/items/${item}/force-unlock`),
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
