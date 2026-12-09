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
export interface Attachment { id: string; kind: 'photo' | 'document'; originalName: string; mediaType: string; sizeBytes: number; createdAt: string; versionId?: string | null; versionLabel?: string | null }
export interface ManifestEntry { path: string; size: number; sha256: string }
export interface Manifest { count: number; totalSize: number; entries: ManifestEntry[] }
export interface ConnStatus { connected: boolean; serverUrl: string | null; deviceId: string | null; lastSyncAt: string | null; pendingChanges: number; scope: string[] }
export interface SyncResult { pushed: number; conflicts: number; pulled: number; blobsUploaded: number; blobsDownloaded: number; denied: string[]; rejected: string[] }
export interface SyncPreview { toSend: Record<string, number>; bytesToSend: number; duplicateClients: string[]; blobsAlreadyOnServer: number }
export interface ConflictVersion { id: string; number: number; comment: string; originalName: string; createdAt: string; sizeBytes: number }
export interface Conflict { id: string; itemId: string; itemName: string | null; detectedAt: string; server: ConflictVersion; incoming: ConflictVersion; current: string | null }
export interface MetaConflict { id: string; entityType: string; entityId: string; label: string | null; field: string; serverValue: string | null; incomingValue: string | null; detectedAt: string }
export interface AuditFilter { action?: string; user?: string; from?: string; to?: string }
export interface ClientRow { id: string; name: string }
export interface ReviewComment { id: string; text: string; createdAt: string; authorName?: string }
export interface Notice { id: string; kind: string; data?: Record<string, string> | null; entityType?: string; entityId?: string; createdAt: string; readAt: string | null }
export interface HandoverRow { id: string; equipmentId: string; equipmentName?: string; note: string; createdAt: string; acknowledgedAt: string | null; from?: string; to?: string; versionIds: string[]; attachmentIds: string[] }
export interface Recipient { id: string; displayName: string; role: string }
export interface DiffLine { op: string; text: string; a: number | null; b: number | null }
export interface DiffHunk { aStart: number; bStart: number; lines: DiffLine[] }
export interface FileChange { path: string; status: 'added' | 'removed' | 'changed'; sizeA?: number | null; sizeB?: number | null }
export interface Compare { kind?: 'text' | 'archive'; a: { id: string; number: number }; b: { id: string; number: number }; added: number; removed: number; unchanged: number; changed?: number; identical: boolean; hunks: DiffHunk[]; files?: FileChange[] }
export interface Item {
  id: string; name: string; kind?: string; currentVersionId?: string | null; referenceVersionId?: string | null;
  lockedByUserId?: string | null; lockedByName?: string | null; lockedAt?: string | null; lockConfirmed?: boolean;
}
export interface DirectoryTest { enabled: boolean; ok: boolean; steps: { step: string; ok: boolean; detail?: string }[]; role?: string; groups?: string[] }
export interface Me { id: string; username: string; displayName: string; role: 'Admin' | 'Engineering' | 'Technician' | 'ReadOnly'; mustChangePassword?: boolean; totpEnabled?: boolean; external?: boolean }
export interface UserRow extends Me { isActive: boolean; clientIds: string[]; siteIds: string[]; email?: string }
export interface ImportLine { line: number; name: string; errors: string[]; warnings: string[] }
export interface ImportResult { created: number; failed: number; lines: ImportLine[] }
export interface IpClash { id: string; name: string; panel: string }
export interface AuditRow { seq: number; at: string; username: string; action: string; details?: string }
export interface BackupInfo { name: string; size: number; createdAt: string; encrypted: boolean }
export interface BackupSchedule { enabled: boolean; timeOfDay: string; keep: number; passwordConfigured: boolean; last?: { ok: boolean; at: string; details?: string } | null }
export interface BackupSummary { createdAt: string; sourceProvider: string; totalRows: number; blobCount: number; blobBytes: number }
export class HttpError extends Error { constructor(public status: number, msg: string, public code?: string) { super(msg); } }
export interface Version {
  id: string; number: number; comment: string; sha256: string; sizeBytes: number;
  originalName: string; state: number | string; createdAt: string; authorName?: string | null; manifestJson?: string | null;
}

/** Random identifier for idempotent writes. `crypto.randomUUID` only exists on HTTPS or localhost; a server reached over plain HTTP on the LAN needs the fallback. */
export function newId(): string {
  if (typeof globalThis.crypto?.randomUUID === 'function') return globalThis.crypto.randomUUID();
  const b = globalThis.crypto.getRandomValues(new Uint8Array(16));
  b[6] = (b[6] & 0x0f) | 0x40; b[8] = (b[8] & 0x3f) | 0x80;
  const h = Array.from(b, (x) => x.toString(16).padStart(2, '0')).join('');
  return `${h.slice(0, 8)}-${h.slice(8, 12)}-${h.slice(12, 16)}-${h.slice(16, 20)}-${h.slice(20)}`;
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

const put = (url: string, body: unknown) => fetch(url, { method: 'PUT', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) }).then(ok<unknown>);
const del = (url: string) => fetch(url, { method: 'DELETE' }).then(ok<void>);

export interface UpdateInfo { current: string; latest: string; available: boolean; url: string; notes: string; publishedAt: string | null; edition: string; applySupported: boolean; assets: { name: string; url: string }[] }

export const packApi = {
  exportPack: async (clientIds: string[], password: string): Promise<Blob> => {
    const r = await fetch('/api/rvpack/export', json({ clientIds, password }));
    if (!r.ok) await ok<never>(r);
    return r.blob();
  },
  importPack: (file: File, password: string) =>
    fetch('/api/rvpack/import', { method: 'POST', headers: { 'X-RvPack-Password': password }, body: file }).then(ok<{ counts: Record<string, number> }>),
};

const auditQuery = (f: AuditFilter, extra: Record<string, string> = {}) => {
  const q = new URLSearchParams(extra);
  if (f.action) q.set('action', f.action);
  if (f.user) q.set('user', f.user);
  if (f.from) q.set('from', new Date(f.from).toISOString());
  if (f.to) q.set('to', new Date(new Date(f.to).getTime() + 86400000).toISOString()); // the whole last day
  return q.toString();
};

export const auditApi = {
  list: (f: AuditFilter, before?: number) => fetch(`/api/audit?${auditQuery(f, { take: '100', ...(before ? { before: String(before) } : {}) })}`).then(ok<AuditRow[]>),
  csvUrl: (f: AuditFilter) => `/api/audit.csv?${auditQuery(f)}`,
  verify: () => fetch('/api/audit/verify').then(ok<{ intact: boolean; firstBrokenSeq: number | null }>),
};

export const api = {
  editClient: (id: string, name: string, reason: string) => put(`/api/clients/${id}`, { name, reason }),
  editSite: (id: string, name: string, reason: string) => put(`/api/sites/${id}`, { name, reason }),
  editPanel: (id: string, name: string, reason: string) => put(`/api/panels/${id}`, { name, reason }),
  editEquipment: (id: string, body: Record<string, unknown>) => put(`/api/equipment/${id}`, body),
  editItem: (id: string, name: string, reason: string) => put(`/api/items/${id}`, { name, reason }),
  deleteNode: (kind: 'client' | 'site' | 'panel' | 'equipment' | 'item', id: string, reason: string) => del(`/api/${kind === 'equipment' ? 'equipment' : kind + 's'}/${id}?reason=${encodeURIComponent(reason)}`),
  comments: (v: string) => fetch(`/api/versions/${v}/comments`).then(ok<ReviewComment[]>),
  addComment: (v: string, text: string) => fetch(`/api/versions/${v}/comments`, json({ text })).then(ok<unknown>),
  notices: () => fetch('/api/notifications').then(ok<Notice[]>),
  readNotice: (id: string) => fetch(`/api/notifications/${id}/read`, { method: 'POST' }).then(ok<void>),
  readAllNotices: () => fetch('/api/notifications/read-all', { method: 'POST' }).then(ok<void>),
  handovers: (box: 'inbox' | 'sent') => fetch(`/api/handovers?box=${box}`).then(ok<HandoverRow[]>),
  acknowledge: (id: string) => fetch(`/api/handovers/${id}/acknowledge`, { method: 'POST' }).then(ok<void>),
  recipients: (eq: string) => fetch(`/api/equipment/${eq}/recipients`).then(ok<Recipient[]>),
  createHandover: (eq: string, b: { toUserId: string; note: string; versionIds: string[]; attachmentIds: string[] }) => fetch(`/api/equipment/${eq}/handovers`, json(b)).then(ok<{ id: string }>),
  compare: (a: string, b: string) => fetch(`/api/versions/${a}/compare/${b}`).then(ok<Compare>),
  compareFile: (a: string, b: string, path: string) => fetch(`/api/versions/${a}/compare/${b}/file?path=${encodeURIComponent(path)}`).then(ok<Compare>),
  clientList: () => fetch('/api/clients').then(ok<ClientRow[]>),
  connStatus: () => fetch('/api/connection/status').then(ok<ConnStatus>),
  connect: (b: { serverUrl: string; username: string; password: string; totp?: string; deviceName: string; allowInsecure: boolean }) => fetch('/api/connection/connect', json(b)).then(ok<ConnStatus>),
  connPreview: () => fetch('/api/connection/preview', { method: 'POST' }).then(ok<SyncPreview>),
  connSync: () => fetch('/api/connection/sync', { method: 'POST' }).then(ok<SyncResult>),
  connScope: (clientIds: string[]) => fetch('/api/connection/scope', { method: 'PUT', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ clientIds }) }).then(ok<ConnStatus>),
  disconnect: () => fetch('/api/connection/disconnect', { method: 'POST' }).then(ok<void>),
  conflicts: () => fetch('/api/conflicts').then(ok<Conflict[]>),
  metaConflicts: () => fetch('/api/metadata-conflicts').then(ok<MetaConflict[]>),
  resolveMeta: (id: string, choice: 'server' | 'incoming') => fetch(`/api/metadata-conflicts/${id}/resolve`, json({ choice })).then(ok<void>),
  resolveConflict: (id: string, versionId: string) => fetch(`/api/conflicts/${id}/resolve`, json({ versionId })).then(ok<void>),
  backups: () => fetch('/api/backups').then(ok<BackupInfo[]>),
  createBackup: (password: string | null) => fetch('/api/backups', json({ password })).then(ok<BackupInfo>),
  uploadBackup: (file: File) => fetch('/api/backups/upload', { method: 'POST', body: file }).then(ok<BackupInfo>),
  inspectBackup: (name: string, password: string | null) => fetch(`/api/backups/${name}/inspect`, json({ password })).then(ok<BackupSummary>),
  restoreBackup: (name: string, password: string | null, confirm: string) =>
    fetch(`/api/backups/${name}/restore`, json({ password, confirm })).then(ok<{ safetyCopy: BackupInfo }>),
  backupSchedule: () => fetch('/api/backup-schedule').then(ok<BackupSchedule>),
  saveBackupSchedule: (s: { enabled: boolean; timeOfDay: string; keep: number }) =>
    fetch('/api/backup-schedule', { ...json(s), method: 'PUT' }).then(ok<BackupSchedule>),
  backupDownloadUrl: (name: string) => `/api/backups/${name}/download`,
  me: () => fetch('/api/me').then(ok<Me>),
  needsSetup: () => fetch('/api/setup').then(ok<{ needsSetup: boolean }>),
  setup: (username: string, displayName: string, password: string) => fetch('/api/setup', json({ username, displayName, password })).then(ok<Me>),
  login: (username: string, password: string, totp?: string) => fetch('/api/login', json({ username, password, totp: totp || undefined })).then(ok<Me>),
  totpSetup: () => fetch('/api/me/totp/setup', { method: 'POST' }).then(ok<{ secret: string; uri: string }>),
  totpEnable: (code: string) => fetch('/api/me/totp/enable', json({ code })).then(ok<Me>),
  totpDisable: (password: string, code: string) => fetch('/api/me/totp/disable', json({ password, code })).then(ok<Me>),
  directoryTest: (username: string, password: string) => fetch('/api/directory/test', json({ username: username || undefined, password: password || undefined })).then(ok<DirectoryTest>),
  resetTotp: (user: string) => post(`/api/users/${user}/totp/reset`),
  ipCheck: (panel: string, ip: string, exclude?: string) => fetch(`/api/panels/${panel}/ip-check?ip=${encodeURIComponent(ip)}${exclude ? `&exclude=${exclude}` : ''}`).then(ok<IpClash[]>),
  importDevices: (panel: string, csv: string, dryRun: boolean) =>
    fetch(`/api/panels/${panel}/equipment/import${dryRun ? '?dryRun=true' : ''}`, { method: 'POST', headers: { 'Content-Type': 'text/csv' }, body: csv }).then(async (r) => (r.status === 422 ? ((await r.json()) as ImportResult) : ok<ImportResult>(r))),
  setReference: (item: string, versionId: string | null, reason: string) => fetch(`/api/items/${item}/reference`, json({ versionId, reason })).then(ok<void>),
  restoreSheet: async (version: string, reason: string, lang: string) => {
    const r = await fetch(`/api/versions/${version}/restore-sheet`, json({ reason, lang }));
    if (!r.ok) return ok<string>(r);
    return URL.createObjectURL(await r.blob());
  },
  reportUrl: (equipment: string, lang: string) => `/api/equipment/${equipment}/report?lang=${encodeURIComponent(lang)}`,
  logout: () => post('/api/logout'),
  updateCheck: () => fetch('/api/update/check').then(ok<UpdateInfo>),
  updateApply: () => fetch('/api/update/apply', { method: 'POST' }).then(ok<{ requested: string }>),
  users: () => fetch('/api/users').then(ok<UserRow[]>),
  createUser: (b: Record<string, unknown>) => fetch('/api/users', json(b)).then(ok<Me>),
  setAccess: (id: string, clientIds: string[], siteIds: string[]) => fetch(`/api/users/${id}/access`, json({ clientIds, siteIds })).then(ok<void>),
  changePassword: (current: string, newPassword: string) => fetch('/api/me/password', json({ current, newPassword })).then(ok<Me>),
  resetPassword: (id: string, password: string) => fetch(`/api/users/${id}/password`, json({ password })).then(ok<void>),
  setActive: (id: string, active: boolean) => fetch(`/api/users/${id}/active`, json({ active })).then(ok<void>),
  itemAudit: (item: string) => fetch(`/api/items/${item}/audit`).then(ok<AuditRow[]>),
  checkOut: (item: string) => post(`/api/items/${item}/checkout`),
  undoCheckOut: (item: string) => post(`/api/items/${item}/undo-checkout`),
  forceUnlock: (item: string, reason: string) => fetch(`/api/items/${item}/force-unlock`, json({ reason })).then(ok<void>),
  tree: () => fetch('/api/tree').then(ok<TreeClient[]>),
  equipment: (id: string) => fetch(`/api/equipment/${id}`).then(ok<Equipment>),
  items: (eq: string) => fetch(`/api/equipment/${eq}/items`).then(ok<Item[]>),
  versions: (item: string) => fetch(`/api/items/${item}/versions`).then(ok<Version[]>),
  createClient: (name: string) => fetch('/api/clients', json({ name })).then(ok<{ id: string }>),
  createSite: (client: string, name: string) => fetch(`/api/clients/${client}/sites`, json({ name })).then(ok<{ id: string }>),
  createPanel: (site: string, name: string) => fetch(`/api/sites/${site}/panels`, json({ name })).then(ok<{ id: string }>),
  createEquipment: (panel: string, body: Record<string, unknown>) => fetch(`/api/panels/${panel}/equipment`, json(body)).then(ok<{ id: string }>),
  createItem: (eq: string, name: string, kind: string) => fetch(`/api/equipment/${eq}/items`, json({ name, kind })).then(ok<{ id: string }>),
  attachments: (eq: string) => fetch(`/api/equipment/${eq}/attachments`).then(ok<Attachment[]>),
  addAttachment: (eq: string, file: File, versionId?: string, operationId?: string) => fetch(`/api/equipment/${eq}/attachments`, { method: 'POST', headers: { 'X-File-Name': encodeURIComponent(file.name), ...(versionId ? { 'X-Version-Id': versionId } : {}), ...(operationId ? { 'X-Operation-Id': operationId } : {}) }, body: file }).then(ok<Attachment>),
  deleteAttachment: (id: string) => fetch(`/api/attachments/${id}`, { method: 'DELETE' }).then(ok<void>),
  attachmentUrl: (id: string, inline = false) => `/api/attachments/${id}/download${inline ? '?inline=true' : ''}`,
  manifest: (version: string) => fetch(`/api/versions/${version}/manifest`).then(ok<Manifest>),
  upload: (item: string, file: File, comment: string) =>
    fetch(`/api/items/${item}/versions`, {
      method: 'POST',
      headers: { 'X-File-Name': encodeURIComponent(file.name), 'X-Comment': encodeURIComponent(comment), 'X-Operation-Id': newId() },
      body: file,
    }).then(ok<Version>),
  setState: (version: string, state: string, reason: string) => fetch(`/api/versions/${version}/state`, json({ state, reason })).then(ok<void>),
  downloadUrl: (version: string) => `/api/versions/${version}/download`,
};

// ---- Resumable upload ------------------------------------------------------

export const RESUMABLE_THRESHOLD = 8 * 1024 * 1024;
const CHUNK = 8 * 1024 * 1024;
const sleep = (ms: number) => new Promise((r) => setTimeout(r, ms));
const hex = (buf: ArrayBuffer) => [...new Uint8Array(buf)].map((b) => b.toString(16).padStart(2, '0')).join('');

export interface UploadHooks { onProgress: (sent: number, total: number, resumedAt?: number) => void; onRetry: () => void }

/**
 * Sends a file in chunks. The session id is remembered in localStorage, so choosing the same file again after a
 * crash or a closed tab continues where the server stopped. Network errors are retried with backoff.
 */
export async function uploadResumable(item: string, file: File, comment: string, hooks: UploadHooks): Promise<Version> {
  const key = `rv.upload.${item}.${file.name}.${file.size}.${file.lastModified}`;
  let id = localStorage.getItem(key);
  let sent = 0;
  let resumedAt: number | undefined;
  if (id) {
    const r = await fetch(`/api/uploads/${id}`).catch(() => null);
    if (r?.ok) { sent = (await r.json()).receivedBytes; resumedAt = sent; } else { id = null; localStorage.removeItem(key); }
  }
  if (!id) {
    const s = await fetch('/api/uploads', json({ fileName: file.name, totalSize: file.size, itemId: item })).then(ok<{ id: string }>);
    id = s.id; localStorage.setItem(key, id);
  }
  hooks.onProgress(sent, file.size, resumedAt);
  let failures = 0;
  while (sent < file.size) {
    const end = Math.min(sent + CHUNK, file.size);
    try {
      const r = await fetch(`/api/uploads/${id}?offset=${sent}`, { method: 'PUT', body: file.slice(sent, end) });
      if (r.status === 409) { sent = (await r.json()).receivedBytes; continue; } // server is at a different offset: follow it
      if (!r.ok) throw new HttpError(r.status, await r.text());
      sent = end; failures = 0; hooks.onProgress(sent, file.size);
    } catch (e) {
      if (e instanceof HttpError && e.status < 500) throw e; // not a network problem
      if (++failures > 5) throw e;
      hooks.onRetry();
      await sleep(Math.min(1000 * 2 ** failures, 15000));
      const st = await fetch(`/api/uploads/${id}`).catch(() => null);
      if (st?.ok) sent = (await st.json()).receivedBytes;
    }
  }
  const sha256 = file.size <= 256 * 1024 * 1024 && globalThis.crypto?.subtle ? hex(await crypto.subtle.digest('SHA-256', await file.arrayBuffer())) : undefined;
  const v = await fetch(`/api/uploads/${id}/complete`, json({ itemId: item, comment, sha256, operationId: newId() })).then(ok<Version>);
  localStorage.removeItem(key);
  return v;
}

export interface InventoryRow {
  id: string; name: string; type: string; manufacturer: string | null; model: string | null; serialNumber: string | null; firmware: string | null; ipAddress: string | null;
  client: string; site: string; panel: string; items: number; lastBackup: string | null; status: 'fresh' | 'stale' | 'never'; duplicateIp: boolean; outOfReference: number;
}
export interface ComplianceResult { total: number; compliant: number; counts: Record<string, number>; devices: { id: string; name: string; client: string; site: string; panel: string; issues: string[] }[]; staleDays: number; lockDays: number }
export const complianceApi = {
  get: (stale: number) => fetch(`/api/compliance?staleDays=${stale}`).then(ok<ComplianceResult>),
  reportUrl: (stale: number, lang: string) => `/api/compliance/report?staleDays=${stale}&lang=${encodeURIComponent(lang)}`,
};
export const overviewApi = {
  inventory: (days: number) => fetch(`/api/inventory?staleDays=${days}`).then(ok<InventoryRow[]>),
  csvUrl: (days: number) => `/api/inventory.csv?staleDays=${days}`,
  search: (q: string) => fetch(`/api/search?q=${encodeURIComponent(q)}`).then(ok<{ devices: InventoryRow[]; items: { id: string; name: string; device: string; client: string; site: string }[] }>),
};
