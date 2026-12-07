# CLAUDE.md: RungVault conventions

Product vision: `README.md`. Design: `docs/phase-1-design.md`. Mandate: `CLAUDE_CODE_PROMPT.md` (French).

## Language
- Repository text (docs, code, comments, commits, PRs) is written in English. `README.fr.md` is the French counterpart.
- The application UI is bilingual: English and French (fr-CA), default from the system language, user-selectable. No hard-coded strings. French terminology: "HMI" (never "IHM").
- Examples and demo data are generic and fictitious; never use real customers, companies, people, IP addresses or programs.

## Non-negotiable rules
- Clean-room: nothing copied or decompiled from proprietary software; no manufacturer logos.
- No writes to industrial equipment; no equipment communication before 1.0.
- No secrets in the repository, no telemetry, no Internet dependency at runtime.
- Immutable versions; soft delete only; never "last write wins" on files.
- Never synchronize by copying the SQLite file.

## Code
- .NET 10, C# (nullable on, warnings as errors), EF Core; React + strict TypeScript.
- UUIDv7 identifiers; idempotent writes (`operation_id`).
- Domain has no infrastructure dependencies; files go through `IBlobStore`.
- Integration tests run on both SQLite and PostgreSQL.

## Repository
- Conventional Commits; SemVer; tags `vX.Y.Z`; Keep a Changelog.
- Work on a branch and open a draft PR. Keep the README honest about what is delivered.
- Done = tests green, lint clean, docs and CHANGELOG updated, i18n complete, CI green.
