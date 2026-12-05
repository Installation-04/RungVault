# API reference

JSON over HTTP under `/api`. No authentication yet. Version: `GET /api/version`.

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
