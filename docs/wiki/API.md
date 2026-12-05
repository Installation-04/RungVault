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
curl -X POST http://localhost:8080/api/items/<itemId>/versions \
  -H "X-File-Name: Line1.ACD" -H "X-Comment: Initial%20backup" \
  --data-binary @Line1.ACD
```

## Uploads, folders and attachments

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
