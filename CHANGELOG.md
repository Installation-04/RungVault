# Changelog

Format: [Keep a Changelog](https://keepachangelog.com/en/1.1.0/); versioning: [SemVer](https://semver.org/).

## [Unreleased]

### Added
- Phase 1 design (`docs/phase-1-design.md`) and conventions (`CLAUDE.md`).
- Skeleton: .NET 10 solution, API, content-addressed disk blob store, EF Core (SQLite/PostgreSQL), React UI with English/French i18n, WebView2 Windows shell, Dockerfile, Docker Compose and CI.
- English primary documentation with a French README (`README.fr.md`).
- Hierarchy (customer, site, zone, panel, device), versioned items with immutable versions (mandatory comment, SHA-256, original name restored on download, idempotent writes), format registry (entries not yet verified against vendor documentation), and the REST endpoints for them.

- Working web UI wired to the API: tree, device sheet, items, upload (dialog and drag and drop), version history with state, download. Desktop host now serves the same API and UI.
- Wiki in `docs/wiki/`.

### Known gaps
- Database is created with `EnsureCreated`; EF migrations are still to do.
- No authentication yet (phase 4); no resumable upload sessions or ZIP manifest yet.
