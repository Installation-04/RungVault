# Backup and restore

A backup is a single `.rvbackup` file containing the whole vault: every table, every stored file and a manifest.

| Part | Content |
| --- | --- |
| `manifest.json` | Format and schema version, source database, creation time, row counts and SHA-256 of every table, SHA-256 and size of every file, last audit hash |
| `data/<Table>.jsonl` | Neutral per-table export (one JSON object per line), the same for SQLite and PostgreSQL |
| `blobs/<sha256>` | The stored files, including those of soft-deleted versions |

Because the table export is neutral, **a backup made on one edition restores on the other** (Local/SQLite ↔ Server/PostgreSQL). This is the supported way to migrate.

## Optional encryption

With a password, the whole archive is encrypted (AES-256-GCM in 1 MiB chunks, key derived with Argon2id). A wrong password, a flipped byte or a truncated file is detected. **There is no password recovery.**

## Use (administrators only)

![Backups dialog](images/11-backups.png)

In the application, the **Backups** button (top right) lists the backups and lets you create one (with an optional password), download it, upload one made elsewhere, **Verify** it and **Restore** it. Restoring requires verifying first, then typing `RESTORE`. The same operations are in the API (`/api/backups`, see [API](API.md)). Backups are stored in `<DataDir>/backups`.

1. **Create** a backup (optionally with a password). Download it and keep a copy off the machine.
2. To restore on another vault, **upload** the file, then **inspect** it: every hash is verified and a summary is returned. Nothing changes yet.
3. **Restore** with `confirm = "RESTORE"`. RungVault first writes a `pre-restore-*.rvbackup` safety copy of the current vault, adds the archive's files to storage and replaces all rows in a single transaction. If anything fails, the database is left as it was.
4. After a restore the users, access lists and audit trail are those of the backup, so existing sessions end: sign in again with the backup's accounts. The restore itself is appended to the restored audit trail.

Stored files are only ever added during a restore, never deleted.

## Automatic backups and retention

Off by default (backups copy every stored file, so they use disk space). An administrator turns them on, and sets the time and how many to keep, in the **Backups** dialog (*Automatic daily backup*). The choice is saved in `schedule.json` in the backup folder, applies without a restart, is audited (`backup.schedule`) and is not part of a backup, so a restore never changes it. Without a saved choice, the configuration below applies:

| Setting | Default | Meaning |
| --- | --- | --- |
| `RungVault:Backup:Enabled` | `false` | Run a backup every day |
| `RungVault:Backup:TimeOfDay` | `02:00` | Local time of the daily run |
| `RungVault:Backup:Keep` | `14` | Keep the newest N automatic backups; older `auto-*` files are deleted |
| `RungVault:Backup:Password` | none | Encrypt automatic backups (set through an environment variable or secret, never in the repository). Configuration only: the screen never stores or shows a password, it only says whether one is set |
| `RungVault:Backup:Dir` | `<DataDir>/backups` | Backup folder |

Manual (`manual-*`), uploaded and `pre-restore-*` files are never deleted automatically. The scheduler only runs while the application is running (on the Windows app, while it is open).

## Safety rules

An archive may only contain `manifest.json`, `data/*.jsonl` and `blobs/<64 hex>` entries, all declared in the manifest. Entries are never extracted to disk by name, so path traversal is impossible; entry sizes are capped while reading, which limits ZIP bombs. Archives from a newer schema version are refused.
