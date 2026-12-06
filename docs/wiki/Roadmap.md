# Roadmap and status

## Works today (0.2 in progress)
Users and roles, per-customer access, sign-in with lockout, check-out/check-in locks with forced unlock, audit trail per item, hierarchy, device sheets, items, immutable versions with comment/SHA-256/state, upload (also by drag and drop), download with original name, deduplication, bilingual UI with light/dark themes, Docker server and Windows host builds in CI.

Backup and restore (API, encryption, schedule, retention, SQLite ↔ PostgreSQL) work, with a screen for them.

## Next
- 0.1: resumable uploads, ZIP project folders, photos/documents.
- 0.2: remaining: user password change/reset, global audit viewer in the UI, HTTPS guidance.
- 0.3: done except a scheduled-backup settings screen. 0.4: published releases. 0.5: connected mode and sync (server API, client engine, screens, metadata merge and tests done; remaining: signed binaries, first release). 0.6: handover and review (done on one server; not synchronized). 0.7: text comparison (generic text diff done). 1.0: stable.

The detailed plan is in [`docs/phase-1-design.md`](../phase-1-design.md).
