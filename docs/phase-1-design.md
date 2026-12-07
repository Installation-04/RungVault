# Phase 1: design

Status: delivered and approved; kept as the reference design. Examples use fictitious data only.

## 1. Architecture decisions

| Layer | Choice | Rationale |
| --- | --- | --- |
| Backend | .NET 10 LTS, ASP.NET Core (REST API + OpenAPI) | One codebase for Local and Server; native streaming of large files |
| Data | EF Core; SQLite (Local), PostgreSQL (Server) | Two migration projects, one test suite run on both |
| UI | React + TypeScript, Vite, in-house components | Dense "Windows application" look; themes via CSS variables |
| Windows shell | WebView2 hosting Kestrel on 127.0.0.1, ephemeral port, per-launch session token | No network exposure; same UI as the web |
| i18n | JSON catalogs, English and French (fr-CA); default from the system language, user-selectable; CI test fails on missing keys or hard-coded strings | Bilingual option |
| Hashing | Argon2id (library to validate) | Security |

### Solution layout

```text
src/
  RungVault.Domain/          entities and rules (states, locks, conflicts), no dependencies
  RungVault.Application/     use cases, interfaces (IBlobStore, IClock, IMailer, ICollector)
  RungVault.Infrastructure/  EF Core, disk blob store, Argon2id, SMTP, safe ZIP
  RungVault.Api/             ASP.NET Core, auth, endpoints, sync API /api/sync/v1
  RungVault.Desktop/         WebView2 shell + local host (SQLite) + installer
web/                         React + TypeScript
tests/                       unit, integration (SQLite + PostgreSQL), e2e, sync
docs/
```

### Cross-cutting principles

- **Edition = configuration**, not a fork.
- **Identifiers**: UUIDv7 generated client-side for every entity; no exposed auto-increment.
- **Change log** (`change_log`): every business write appends a row; basis for sync and audit.
- **Idempotency**: every write command carries an `operation_id`; replaying changes nothing.
- **Blob storage** behind `IBlobStore` (SHA-256 addressed, atomic write, deduplicated).
- No Internet dependency at runtime; no secrets in the repository.

## 2. Data schema

Conventions: `id` UUIDv7; `created_at`, `updated_at` UTC; `deleted_at` for soft delete; `origin_device_id` and `row_version` on syncable tables (present from the start to avoid later migrations).

| Area | Tables |
| --- | --- |
| Hierarchy | `client`, `site`, `zone` (optional), `panel`, `equipment_type` (extensible), `equipment` (make, model, catalog no., serial no., firmware, IP, mask, gateway, VLAN, required software and version, notes), `equipment_attachment` |
| Files | `versioned_item` (file or project folder, lock fields, `local_only`), `item_version` (immutable: number, parent, author, date, mandatory comment, SHA-256, size, original name, state, manifest, conflict flag), `file_format`, `blob`, `upload_session` (resumable uploads) |
| Security | `app_user` (Argon2id hash, role, lockout), `user_client_access`, `audit_log` (append-only, hash-chained), `app_setting` |
| Sync and collaboration (used in phases 7-8) | `device`, `server_profile`, `change_log`, `sync_scope`, `sync_conflict`, `handover`, `handover_attachment`, `review_comment`, `notification`, `backup_job`, `backup_run` |

Key rules:
- A version is never modified or physically deleted; soft delete hides it.
- Check-out sets the lock; check-in creates a new version and releases it. Forced unlock: administrator only, audited.
- Sync conflict: two versions with the same parent are both kept (conflict branch) and a human picks the current one.
- Offline check-out is shown as unconfirmed until the server confirms it.

## 3. Format registry

Each entry needs a public source URL and verification date before phase 3 ships. Unverified entries are marked as such. Unknown formats are always accepted.

| Extension | Tool | Text/comparable | Confidence |
| --- | --- | --- | --- |
| .ACD, .RSS, .RSP | Rockwell controller projects | no | high / high / medium |
| .L5X, .L5K | Rockwell exports | yes | high |
| .MER, .APA | Rockwell HMI application files | no | high |
| .zap13…zap20 | Siemens TIA Portal archives | no | high |
| .STU, .STA | Schneider Control Expert | no | high |
| .ZEF, .XEF | Schneider Control Expert exports | .XEF yes (XML) | medium |
| .smbp, .project | Schneider Machine Expert | to confirm | medium |
| .cxp, .smc2 | Omron CX-Programmer, Sysmac Studio | no | medium |
| .cfg, .txt | Switch configurations | yes | high |

## 4. Main window mockup

```text
┌─ RungVault ─────────────────────────────────────────────────────────────┐
│ File  Edit  View  Tools  Help                                 [Offline] │
│ [New] [Upload] [Download] [Check out] [Check in] [Sync]                 │
├─────────────────┬───────────────────────────────────────────────────────┤
│ ▾ Customer A    │ Name ▲         Version  State      Author   Date  Lock │
│  ▾ Plant 1      │ Line1.ACD      v12      Production tech1    …     —    │
│   ▾ North zone  │ HMI_P1.apa     v4       Validated  tech2    …     🔒 tech2│
│    ▾ Panel P1   ├───────────────────────────────────────────────────────┤
│       ▫ PLC-01  │ [Details] [History] [Documents] [Audit]               │
│       ▫ HMI-01  │ Make, model, catalog no., serial, firmware,           │
│       ▫ VFD-01  │ IP / mask / gateway / VLAN, required software…        │
├─────────────────┴───────────────────────────────────────────────────────┤
│ Ready · 3 files selected                              User · v0.1.0     │
└─────────────────────────────────────────────────────────────────────────┘
```

Resizable splitters (positions remembered), context menus, double-click opens details, drag-and-drop upload onto a device, keyboard shortcuts, sortable and filterable columns, light/dark themes, connection and unconfirmed-lock indicators in the status bar.

## 5. Risks and mitigations

| # | Risk | Mitigation |
| --- | --- | --- |
| R1 | Path traversal, ZIP bombs | Normalized entry names, reject `..`, absolute paths and symlinks; limits on size, entry count and ratio; streamed manifest |
| R2 | Large-file corruption | Streaming, temp file + atomic rename, SHA-256 check, resumable sessions |
| R3 | SQLite corruption during sync | Never copy the file; sync via change log and API |
| R4 | Silent conflicts | Immutable versions, kept branches, human resolution |
| R5 | Leakage between companies | Per-server profiles, isolated storage and tokens, explicit test |
| R6 | Access control bypass via sync | Server-side per-customer filtering on every sync request |
| R7 | Lost device | Encrypted local data, revocable token, offline expiry |
| R8 | SQLite/PostgreSQL drift | Same integration tests on both; common type subset; neutral backup format |
| R9 | Audit tampering | Hash chain, append-only privileges, integrity check in UI |
| R10 | Brute force | Attempt limiting, temporary lockout, Argon2id |
| R11 | Dependencies and licenses | Dependencies must permit use in proprietary software, automated vulnerability audit, SBOM per release |
| R12 | Clean-room breach | No vendor assets; original or freely licensed icons |
| R13 | WebView2 missing | Installer detects it and offers the evergreen runtime |
| R14 | Local host exposure | 127.0.0.1 only, per-launch token, Host/Origin checks |

## 6. Backup and restore

`.rvbackup` archive: `manifest.json` (schema version, source edition, per-entry hashes), `data/*.jsonl` (neutral per-table export), `blobs/` (SHA-256 addressed), optional AES-256-GCM encryption with an Argon2id-derived key. Restore: validate manifest and hashes, confirm, automatic safety copy, transactional replacement. SQLite ↔ PostgreSQL migration = back up on one side, restore on the other.

## 7. Test plan

| Level | Content |
| --- | --- |
| Unit | Version states, locks, conflict rules, roles and customer scope, path normalization, i18n key completeness |
| Integration | Same scenarios on SQLite and PostgreSQL; migrations from scratch and from the previous version |
| Files | Multi-GB streams, resume after interruption, deduplication, booby-trapped ZIPs |
| Backup | Back up, wipe, restore, compare; encrypted and plain; SQLite → PostgreSQL and back |
| Security | Lockout, out-of-scope access denied, immutable audit, chain verification |
| Sync (phase 7) | Two clients + one server, simulated network cuts, conflicts, resume, revocation, replay idempotency |
| UI | Component tests + Playwright e2e in English and French, both themes |
| CI | Linux: tests + Docker build; Windows: exe build; lint; published checksums |

## 8. Delivery plan

| Phase | Deliverable | Version |
| --- | --- | --- |
| 2 | Skeleton, CI, i18n and themes | 0.0.x |
| 3 | Hierarchy, devices, files, versions | 0.1 |
| 4 | Users, check-out/check-in, audit | 0.2 |
| 5 | Backup/restore | 0.3 |
| 6 | Publishing | 0.4 |
| 7 | Connected mode, sync | 0.5 |
| 8 | Handover, review, text comparison | 0.6-0.7 |

## 9. Assumptions

No code signing initially (SmartScreen will warn); tests sized at 5 GB; one server per company, no multi-tenancy.
