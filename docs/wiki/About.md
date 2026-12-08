# About RungVault

**RungVault is a self-hosted vault for industrial automation backups.** It keeps the programs and configurations of PLCs, HMIs, drives and managed switches, from any manufacturer, organized by customer, site, panel and device, with every version kept together with its author and the reason for the change.

## Why it exists

A backup that cannot be found, or that nobody can tell is the right one, is a backup that does not help during a breakdown. RungVault gives a technician the file they need, its history, and who has it right now.

## What it is

- **Two editions from one code base.** A Windows application that works on one computer, offline, and a server (Docker, or a Linux host or LXC container) shared by a team. An installation can be *connected* to a server and stays in step with it.
- **Versions never change.** Every upload is a new immutable version with a mandatory comment, an author, a date and a SHA-256. Deletion is logical; the audit trail is append-only and hash-chained.
- **Teamwork.** Check-out locks, a review flow (draft, in review, approved, in production), comments, handovers, notifications and a line-by-line text comparison.
- **Your data stays with you.** On your computer or your server. No cloud service and no telemetry; nothing needs the Internet at run time.
- **Bilingual.** The interface is in English and in French (Canada).

## What it is not

- It does **not talk to equipment**. Nothing is read from or written to a PLC, drive or switch; you export and load files with the manufacturer's own tools.
- It does **not open vendor files**. Binary formats are stored intact; the format registry only labels them (see [File formats](File-formats.md)).
- It contains **nothing copied from proprietary software**, and no manufacturer logos (clean-room rule).

## Status

Version **0.1.0** is the first release. The Windows binaries are not code-signed yet, and the release has had little use in the field: treat it as early software. [Roadmap and status](Roadmap.md) lists what works and what does not; [Sync](Sync.md) has the honest list of what is not synchronized.

## License

Free software under the **GNU AGPL v3**: use, study, modify and share it; a modified version offered over a network must have its source published. A commercial license may be available from the copyright holder. See the [LICENSE](../../LICENSE) and [NOTICE](../../NOTICE) files. The product also runs under a license key system (30-day evaluation, then Community ceilings, then a license you buy): see [Licensing](Licensing.md). Vulnerabilities are reported as described in [SECURITY.md](../../SECURITY.md).

## Where to go next

[Installation](Installation.md) · [User guide](User-guide.md) · [Security](Security.md) · [Development](Development.md) · [FAQ](FAQ.md)
