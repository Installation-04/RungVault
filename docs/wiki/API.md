# API reference

JSON over HTTP under `/api`. Authentication is a session cookie (`SameSite=Strict`, HTTP-only). Every endpoint except `/health`, `/version`, `/setup`, `/login`, `/logout` and `/me` needs a session; `401` = not signed in, `403` = role too low, `404` = unknown or outside the user's customers, `409` = locked by someone else. Version: `GET /api/version`.

| Method and path | Purpose |
| --- | --- |
| `GET /api/setup`, `POST /api/setup` | First-run status; create the first administrator (only while no user exists) |
| `POST /api/login`, `POST /api/logout`, `GET /api/me` | Session (`429` when the account is locked out) |
| `GET/POST /api/users` | Administrators: list and create users |
| `POST /api/users/{id}/access`, `/active` | Customer access list; activate or deactivate |
| `POST /api/items/{id}/checkout`, `/undo-checkout`, `/force-unlock` | Locks (`force-unlock` is administrator-only) |
| `GET /api/items/{id}/audit` | Audit entries for an item |
| `GET/POST /api/backups` | Administrators: list; create (`{ "password": null }`) |
| `GET/PUT /api/backup-schedule` | Administrators: daily automatic backup `{ enabled, timeOfDay: "HH:mm", keep: 1-365 }` (the GET also returns `passwordConfigured`); `400` when invalid |
| `GET /api/backups/{name}/download`, `POST /api/backups/upload` | Download an archive; upload one (raw body) |
| `POST /api/backups/{name}/inspect` | Verify and summarize (`{ "password": null }`); `422` with `password_required`, `wrong_password`, `too_new` or `invalid` |
| `POST /api/backups/{name}/restore` | `{ "password": null, "confirm": "RESTORE" }` |
| `GET /api/audit`, `GET /api/audit/verify` | Administrators: recent entries; chain verification |

| Method and path | Purpose |
| --- | --- |
| `GET /api/health` | Liveness |
| `GET /api/tree` | Customers → sites → panels → devices |
| `POST /api/clients`, `GET /api/clients` | Create / list customers (`{ "name": "…" }`) |
| `POST/GET /api/clients/{id}/sites` | Sites of a customer |
| `POST /api/sites/{id}/zones` | Create a zone |
| `POST/GET /api/sites/{id}/panels` | Panels (optional `zoneId`) |
| `POST/GET /api/panels/{id}/equipment` | Devices (full sheet fields) |
| `GET /api/equipment/{id}` | One device |
| `POST/GET /api/equipment/{id}/items` | Items of a device |
| `POST /api/items/{id}/versions` | Upload a version: raw body; headers `X-File-Name`, `X-Comment` (URL-encoded, mandatory), optional `X-Operation-Id` |
| `GET /api/items/{id}/versions` | Version history, newest first |
| `POST /api/versions/{id}/state` | `{ "state": "draft" \| "validated" \| "production" }` |
| `GET /api/versions/{id}/download` | Download with the original file name |
| `GET /api/formats/{fileName}` | Format registry lookup |

Example:

```bash
curl -X POST http://localhost:8741/api/items/<itemId>/versions \
  -H "X-File-Name: Line1.ACD" -H "X-Comment: Initial%20backup" \
  --data-binary @Line1.ACD
```

## Uploads, folders and attachments

Attachments (`POST /api/equipment/{id}/attachments`) accept `X-Version-Id` (tie the file to a version of one of this device's programs; 404 otherwise) and `X-Operation-Id` (a retry with the same id returns the stored attachment, `200`, instead of storing it twice). `GET /api/backup-schedule` also returns `last: {ok, at, details}`, the result of the last automatic backup. `POST /api/users/{id}/access` takes `{clientIds, siteIds?}`; a customer with no site listed is open to all its sites, and a call that does not mention `siteIds` leaves the sites unchanged.

| Endpoint | Purpose |
|---|---|
| `POST /api/uploads` | Start a resumable upload (`fileName`, `totalSize`, `itemId`) |
| `GET /api/uploads/{id}` | Received bytes (to resume) |
| `PUT /api/uploads/{id}?offset=N` | Append a chunk; `409 offset_mismatch` returns the server offset |
| `POST /api/uploads/{id}/complete` | Create the version (`itemId`, `comment`, optional `sha256`, `operationId`); `422 hash_mismatch` |
| `DELETE /api/uploads/{id}` | Abandon an upload |
| `GET /api/versions/{id}/manifest` | ZIP contents of a project-folder version |
| `GET/POST /api/equipment/{id}/attachments` | List / add photos and documents (raw body, `X-File-Name`) |
| `GET /api/attachments/{id}/download[?inline=true]` | Download; inline only for raster images |
| `DELETE /api/attachments/{id}` | Soft delete |

Unsafe ZIP archives are refused with `422 unsafe_archive`.

## Connected mode (local installation, administrator)

| Endpoint | Purpose |
|---|---|
| `GET /api/connection/status` | Connected?, server, last sync, pending changes, offline scope |
| `POST /api/connection/connect` | `serverUrl`, `username`, `password`, `deviceName`, `allowInsecure` |
| `POST /api/connection/preview` | What the first sync would send, and duplicates |
| `POST /api/connection/sync` | Push then pull; returns counts, conflicts, denied/rejected items |
| `PUT /api/connection/scope` | `clientIds`: customers kept offline |
| `POST /api/connection/disconnect` | Forget the server locally |

## Synchronization API v1 (server)

Header `X-RungVault-Sync: 1` on every call; `Authorization: Bearer <deviceId>.<secret>` except `info` and `devices`.

| Endpoint | Purpose |
|---|---|
| `GET /api/sync/v1/info` | Protocol version |
| `POST /api/sync/v1/devices` | Register a device with user name and password; returns the token once |
| `GET /api/sync/v1/changes?since=N&limit=&clients=` | Changes after a cursor, limited to the account's customers |
| `POST /api/sync/v1/push` | Batch of creations / new versions; per-operation status `created`, `exists`, `conflict`, `denied`, `parent_missing`, `blob_missing`, `invalid` |
| `POST /api/sync/v1/preview` | Existing customers by name and known files |
| `POST /api/sync/v1/blobs/exists` | Which hashes the server lacks |
| `PUT /api/sync/v1/blobs/{sha}` | Upload a file (hash verified) |
| `POST /api/sync/v1/blobs/{sha}/session` | `{size}`: open or find the resumable upload session; returns `{id, received}` |
| `PATCH /api/sync/v1/blobs/uploads/{id}?offset=N` | Append a chunk; 409 `offset_mismatch` with `received` when the offset is wrong |
| `POST /api/sync/v1/blobs/uploads/{id}/complete` | Verify the checksum and store the file |
| `GET /api/sync/v1/blobs/{sha}` | Download a file (range requests; scope enforced) |
| `GET /api/devices`, `DELETE /api/devices/{id}` | List / revoke devices (admin: all; others: own) |
| `GET /api/conflicts`, `POST /api/conflicts/{id}/resolve` | Open conflicts / choose the current version (`versionId`) |

## Review, handover, notifications, comparison

| Endpoint | Purpose |
|---|---|
| `POST /api/versions/{id}/state` | `draft`, `inreview`, `validated` (shown as Approved), `production`; `409 invalid_transition` when the step is not allowed |
| `GET/POST /api/versions/{id}/comments` | Review comments (`text`) |
| `GET /api/equipment/{id}/recipients` | People who can receive a handover on this device |
| `POST /api/equipment/{id}/handovers` | `toUserId`, `note`, `versionIds`, `attachmentIds` |
| `GET /api/handovers?box=inbox\|sent` | Own handovers |
| `POST /api/handovers/{id}/acknowledge` | Recipient confirms |
| `GET /api/notifications[?unread=true]`, `POST /api/notifications/{id}/read`, `POST /api/notifications/read-all` | Own notifications |
| `GET /api/versions/{a}/compare/{b}` | Two versions of the same item. `kind: "text"`: line diff (`added`, `removed`, `unchanged`, `hunks`); `422 not_text`, `413 too_large`. `kind: "archive"` for project folders: `files:[{path, status: added\|removed\|changed, sizeA, sizeB}]` and the counts |
| `GET /api/versions/{a}/compare/{b}/file?path=` | Line diff of one text file inside two project-folder versions (a file missing on one side reads as empty) |
| `POST /api/versions/{id}/restore-sheet` | `{reason, lang}`: returns the printable restore sheet (HTML); needs the write right; the reason is audited and added as a note on the version |

## Audit trail (administrators)

| Endpoint | Purpose |
|---|---|
| `GET /api/audit?take&action&user&entityType&from&to&before` | Newest first; `action` matches by substring, `before` is the sequence number of the last entry already shown |
| `GET /api/audit.csv?action&user&entityType&from&to` | Same filters, oldest first, up to 50,000 rows |
| `GET /api/audit/verify` | Walks the hash chain; reports the first broken entry |

## Passwords

| Endpoint | Purpose |
|---|---|
| `POST /api/me/password` | `{current, newPassword}` (10+ characters, different from the current one); 403 `wrong_password`, 429 when locked out; the calling session stays signed in, others end |
| `POST /api/users/{id}/password` | Administrator: `{password}` temporary; the person must change it (`password_change_required` 403 on every other call until they do, `mustChangePassword` in `/api/me`) |

## Second factor

| Endpoint | Purpose |
|---|---|
| `POST /api/login` | `{username, password, totp?}`; 401 `{code:"totp_required"}` when the account has a second factor and no code was sent, 401 `totp_invalid` for a wrong or reused code |
| `POST /api/me/totp/setup` | New secret `{secret, uri}` (`otpauth://`), not active yet; 409 when already on |
| `POST /api/me/totp/enable` | `{code}`; 403 `totp_invalid` |
| `POST /api/me/totp/disable` | `{password, code}` (no password for directory accounts) |
| `POST /api/users/{id}/totp/reset` | Administrator: removes the person's second factor |

## Devices, reference version, reports

| Endpoint | Purpose |
|---|---|
| `GET /api/panels/{id}/ip-check?ip&exclude` | Other devices of the same site that already use the address |
| `POST /api/panels/{id}/equipment/import[?dryRun=true]` | CSV body (`text/csv`, up to 2 MB and 1,000 lines). Answers `{created, failed, lines:[{line, name, errors, warnings}]}`; all or nothing (422 when a line has an error) |
| `POST /api/items/{id}/reference` | `{versionId, reason}`: the version known to run on the machine (`versionId: null` clears it); needs the approval right |
| `GET /api/equipment/{id}/report?lang=en\|fr-CA` | Printable HTML report of a device: sheet, versions, notes and reasons |
| `GET /api/compliance[?staleDays&lockDays]`, `/api/compliance/report?lang=` | What each device lacks for an audit (`never`, `stale`, `noReference`, `outOfReference`, `noProduction`, `duplicateIp`, `noIp`, `noSerial`, `longLock`) and a printable report |
| `POST /api/directory/test` | Administrator: `{username?, password?}`; steps `connect`, `tls`, `bind`, `lookup`, `role` with `ok` and the server's words; read only |
| `GET /api/inventory`, `/api/inventory.csv`, `/api/search?q` | Last backup of each device, duplicate addresses, devices out of their reference version; search; CSV inventory |

## Transfer packages

| Endpoint | Purpose |
|---|---|
| `POST /api/rvpack/export` | `{clientIds, password}` (password of 8+ characters); returns the `.rvpack` file; customers outside the account's scope answer 404 |
| `POST /api/rvpack/import` | Raw body = the package, password in the `X-RvPack-Password` header; needs write rights; answers `{counts}` by status; 403 wrong password, 422 invalid or too new |

## Metadata conflicts

| Endpoint | Purpose |
|---|---|
| `GET /api/metadata-conflicts` | Open field conflicts in scope: entity, field, base/server/incoming values |
| `POST /api/metadata-conflicts/{id}/resolve` | `{"choice":"server"\|"incoming"}`; `State` and `DeletedAt` need engineering |

The push operation accepts an optional `base` (field to starting value) on edits; statuses `updated` and `conflict` are added.

## Editing and deleting

| Endpoint | Purpose |
|---|---|
| `PUT /api/clients/{id}`, `/sites/{id}` (`name`, optional `address`), `/zones/{id}`, `/panels/{id}`, `/items/{id}` | Rename |
| `PUT /api/equipment/{id}` | Edit the whole device sheet |
| `DELETE /api/clients/{id}`, `/sites/{id}`, `/panels/{id}`, `/equipment/{id}`, `/items/{id}` | Soft delete (engineering or administrator); a checked-out item answers `409 locked` |

Deleted rows are hidden, never erased; files and history are kept. The audit trail records which device-sheet fields changed, not their values.
