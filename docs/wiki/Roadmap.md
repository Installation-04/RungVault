# Roadmap and status

## Works today (0.2 in progress)
Users and roles, per-customer access, sign-in with lockout, check-out/check-in locks with forced unlock, audit trail per item, hierarchy, device sheets, items, immutable versions with comment/SHA-256/state, upload (also by drag and drop), download with original name, deduplication, bilingual UI with light/dark themes, Docker server and Windows host builds in CI.

Backup and restore (API, encryption, schedule, retention, SQLite ↔ PostgreSQL) work, with a screen for them.

Licensing works offline: signed license files, a 30-day evaluation, limits on users, customers and devices, a connected-mode module, offline activation and revocation lists (see [Licensing](Licensing.md)). Simultaneous sign-in seats (floating) and optional online activation are included.

## Next
- 0.1: resumable uploads, ZIP project folders, photos/documents.
- 0.2: done.
- 0.3: done. 0.4: published releases. 0.5: connected mode and sync (server API, client engine, screens, metadata merge and tests done; remaining: signed binaries, first release). 0.6: handover and review (done; comments synchronize, handovers and notifications stay local). 0.7: text comparison (generic text diff done). 1.0: stable.

The detailed plan is in [`docs/phase-1-design.md`](../phase-1-design.md).
