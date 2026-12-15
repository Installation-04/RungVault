# Changelog

Format: [Keep a Changelog](https://keepachangelog.com/en/1.1.0/); versioning: [SemVer](https://semver.org/).

## [Unreleased]

## [0.9.1] - 2026-12-15

### Changed
- The device wizard has a **Create now** button from the first step (only the name is required); when editing, **Go to review** jumps to the last step where the reason is asked. The window keeps the same height on every step.

## [0.9.0] - 2026-12-14

### Changed
- Opening a device now opens its first file and shows the version history; a newly created file is selected right away. The details tab lists only what is filled in, and an empty history says how to add a version.
- Easier navigation: the toolbar shows one highlighted "+ New …" button for what is selected (customer, site, panel, device, file) instead of five always-visible buttons, and only the file actions that apply to a device. Selecting a customer, site or panel lists what it contains instead of an empty page. Password, two-step verification and sign out moved into a menu under your name.

## [0.8.2] - 2026-12-10

### Fixed
- Release process: pushing `release/vX.Y.Z` twice no longer leaves two drafts for one tag (the workflow replaces the earlier draft), and `scripts/publish-release.sh` publishes the most recent draft if several exist.

## [0.8.1] - 2026-12-10

### Fixed
- Release 0.8.0 was never published (two draft releases were created for the same tag). 0.8.1 carries exactly the 0.8.0 content below.

## [0.8.0] - 2026-12-09

### Added
- Drive backup files of several brands (ABB, Yaskawa verified; Rockwell unverified) are labelled, and a new **Instrument (HART / FDT)** device type with PACTware / AMS suggestions. Files are stored as-is.
- Comparison of two versions of a **project folder** (ZIP): the files added, removed or changed, and a line-by-line comparison of any text file inside.
- **Restore sheet** for a version: a printable procedure with the device identity, the file and its SHA-256, warnings (not the reference, not the latest, not in production, checked out), a checklist and a sign-off. It asks for a reason (audit trail and a note on the version). RungVault still never writes to equipment.
- **Compliance** window and printable report: backups, reference and production versions, addresses, serial numbers, programs left checked out.
- Photos and documents can be tied to a version of a program; **Take a photo** opens the camera; a repeated upload with the same operation id is stored once.
- The page can be **installed** and opens without a network (service worker: application shell only, nothing from the API is cached); **Scan a device label** reads QR labels with the camera; photos taken without a network wait in the browser and are sent later.
- Access can be limited to **some sites** of a customer; everything below the other sites reads as missing, and whole-customer features (synchronization, packs) do not open a customer seen only in part.
- **Test the directory** in Users: connection, secure channel, sign-in, lookup and role, step by step. The directory client is now tested against a real OpenLDAP (the Linux CI job starts one).
- Each automatic backup is read back and verified; the result of the last one is shown, and a failure notifies the administrators and is audited.

### Changed
- Database schema version 10 (two migrations: attachment link to a version, site access).

## [0.7.1] - 2026-12-09

### Changed
- Help > Documentation now opens the documentation inside the application (the whole wiki and its screenshots, bundled at build time, with a search box and links between pages) instead of a link to GitHub, so it reads offline. Links to files outside the wiki still point to the project site.

## [0.7.0] - 2026-12-09

### Added
- Two-step verification (TOTP, RFC 6238) for each account: enrolment with a QR code drawn locally, a code asked at sign-in (and on the Connection screen), one use per code, administrator reset.
- Directory sign-in (LDAP / Active Directory, `RungVault:Ldap:*`): read-only bind, accounts created at first sign-in, role from groups, local accounts kept as a fallback.
- Import devices from a CSV file (File menu; checked first, all or nothing), with duplicate IP warnings in the import and in the device wizard.
- Reference version of a program (the one known to run on the machine) and a flag when the latest version differs.
- Printable device report (sheet, versions, notes, reasons) and printable QR labels that open a device.
- Reminders for devices without a recent backup (`RungVault:Reminders:StaleDays`, default 30; e-mail only when SMTP is configured).

## [0.6.1] - 2026-12-08

### Fixed
- Check-in and upload failed with "crypto.randomUUID is not a function" when the server is reached over plain HTTP (for example by its LAN address): the browser only offers that function on HTTPS or localhost. The web interface now builds the identifier itself and skips the optional SHA-256 pre-check where the browser does not provide it.

## [0.6.0] - 2026-12-08

### Added
- Updates from the web interface (Help > Check for updates…, administrators): checks the latest release only when asked, shows the release notes, and on a Linux install made with the script (`systemd`) updates the server in place through a root-owned update service (the application only writes a request file; the script accepts a plain `x.y.z` and verifies the download against `SHA256SUMS`). The Windows app links to the installer; other installations show the command. `RungVault:Update:Url` (empty turns the check off) and `RungVault:Update:RequestFile` configure it.
- Traceability by technician: every change (version state, device sheet edit, rename, deletion, forced unlock) now asks for a reason. The reason goes into the audit trail with the person who made it and is added as a note on the version(s) concerned; the History tab shows the author of each version. `RungVault:Audit:RequireReason=false` relaxes the rule (default: required). The API answers `422 reason_required` when the reason is missing.
- Tools > Backup status and search: last backup of every device (up to date / outdated / never, threshold in days), duplicate IP addresses within a site, global search (device, IP, serial number, program) and CSV inventory export (scoped to the customers the user can access; spreadsheet formulas neutralised). API: `GET /api/inventory`, `/api/inventory.csv`, `/api/search`.
- Filter box above the tree (customers, sites, panels, devices).
- `install-linux.sh` keeps a copy of itself in the install folder, and has an `apply-request` action used by the update service.

## [0.5.0] - 2026-12-08

### Added
- Device wizard: New device and Edit device are now a five-step assistant (identity, make and model, software and firmware, network, review). Manufacturer, model, required software and software version are drop-down suggestions (common manufacturers and families of PLCs, HMIs, drives and managed switches, and their engineering software) that also accept free text; the IP address, subnet mask, gateway and VLAN are checked before saving. The suggestions are built into the application (nothing is fetched online); firmware versions are typed in, because manufacturers publish them per exact catalog number.

### Changed
- Web interface: the License window, the evaluation/limits banner and the license strings are removed (the license API stays, see the Licensing page). The menu bar (File, Edit, View, Tools, Help) now works; Tools holds notifications, conflicts and the administration windows; Help has the documentation link and About. A first-run hint explains where to start. The limit message no longer points to a License window.

### Changed (edition)
- The Connection screen (connect to a server, synchronize) is shown in the Windows app only, no longer in the web interface of the Server edition. `GET /api/version` also returns the edition.

### Changed (limits)
- Without a license, users, customers and devices are no longer limited (the former Community ceilings of 2, 1 and 10 are gone); only connected mode stays closed after the evaluation. A license can still set limits.

### Fixed
- Upload: with a device selected, **Upload** works without creating an item first (the file goes to the item of the same name, or to a new item named after the file), and the item stays selected with its history after the upload.

## [0.4.1] - 2026-12-08

### Fixed
- `install-linux.sh --mode native` no longer needs the source code: when the script is downloaded alone (customers, LXC containers), it downloads the prebuilt server (`RungVault-linux-x64.tar.gz` or `RungVault-linux-arm64.tar.gz`) from the release, verifies it against `SHA256SUMS` and installs it. No .NET SDK or Node.js is installed in that case.

### Added
- The Release workflow builds and attaches the Linux server archives (x64 and arm64); the publish script requires them.

### Changed
- README: presents the project and product only; license and version history stays in the CHANGELOG and `NOTICE`.

## [0.4.0] - 2026-12-08

### Changed
- License: the source code is now free software under the **GNU AGPL v3** (`LICENSE`, `NOTICE`), replacing the proprietary, source-available license of 0.2.0 and 0.3.0. A commercial license may be offered by the copyright holder. License keys now sell official builds, updates and support; the key checks stay in the application but are not copy protection. Contributions are accepted under the AGPL with a right for the copyright holder to relicense them. README, README.fr, About, FAQ, Licensing, CONTRIBUTING and the image label are updated.
- README and README.fr: the install section now starts with the download of `install-linux.sh` from the latest release (the showcase build points the link at the showcase repository).

## [0.3.0] - 2026-12-08

### Changed
- The server default port is now **8741** (was 8080): the installation script, `docker-compose.yml` (`RV_PORT`, `RV_BIND` in `.env`) and the docs. The Docker image still listens on 8080 inside the container.

### Added
- Customer installation without the source code: `scripts/install-linux.sh` (Docker mode) downloads the published image (`--image`, `--version`) and writes its own Compose and Caddy files. The Release workflow labels the image and also pushes `latest` for stable releases. Checked with `--dry-run`, `shellcheck` and `docker compose config` only.
- `scripts/install-linux.sh` has a Docker mode, now the default outside LXC containers: it installs Docker when missing (official script), writes `.env` with a generated database password, starts Docker Compose, optionally with Caddy and automatic HTTPS (`--https-host`). Native `systemd` mode stays available with `--mode native`. README, README.fr and the Installation page document it. Checked with `--dry-run` and `shellcheck` only.

## [0.2.0] - 2026-12-08

### Changed
- README, README.fr and the About page mention the licensing system and its honest limits.

### Added
- Definitive signing key `k2` is trusted next to the provisional `k1`; sign new licenses with `k2` and remove `k1` in a later release.
- Floating licenses: a license can limit the people signed in at the same time on a server (`concurrent` limit, `rungvault-license sign --concurrent N`, activation-service plans). Seats are taken at sign-in, freed at sign-out or after 15 minutes idle; administrators are never refused; device sync and the Windows app are not counted. Refusals are HTTP 402 `license_seats` (en and fr-CA).
- Reference activation service (`tools/RungVault.ActivationService`): turns purchase codes into signed, installation-bound licenses; plans in configuration, per-code installation limit with free re-activation, activation log, admin API, signed revocation list, signed purchase webhook, rate limit, Dockerfile. Codes are stored hashed.
- Online license activation (optional): an activation code typed in the License window is sent, with the installation identifier, edition and version only, to the vendor's HTTPS service (`ProductInfo.ActivationUrl` or `RungVault:License:ActivationUrl`), and the returned license is installed. File activation keeps working. The first signing key (k1) is in `ProductInfo.TrustedPublicKeys`.
- Licensing: signed license files verified offline (ECDSA P-256), 30-day evaluation, Community ceilings, grace period, limits on users, customers and devices, a "connected" module (connection, sync API, package import), installation-bound licenses with offline activation requests, signed revocation lists, a License window and banner (en and fr-CA), audit entries, and the `rungvault-license` tool to create keys and sign licenses. A missing or expired license never hides or deletes data. See `docs/wiki/Licensing.md` and `docs/licensing-vendor.md`.
- Private source with a public showcase repository: the `wiki`, `release` and `publish-release` workflows act on the repository named by the variable `PUBLIC_REPO` when it is set (README, LICENSE, SECURITY, CHANGELOG and screenshots are synced too). See `docs/public-repo.md`.
- Wiki publication: `scripts/build_wiki.py` and the `wiki` workflow sync `docs/wiki` to the GitHub Wiki (links rewritten, sidebar generated). New About page.
- Wiki screenshots (`docs/wiki/images`), produced by `e2e/screenshots/capture.mjs` from fictitious demo data; the user guide is rewritten around them.
- `scripts/publish-release.sh` and a manual *Publish release* workflow to publish a draft release after checking its files.

### Fixed
- A custom device type is shown as written instead of a raw translation key.
- README and wiki no longer say that no release exists or that synchronization is missing.

### Security
- Test runner (vitest) updated to clear advisories in its dependencies (development only; nothing shipped was affected). `npm audit` and `dotnet list package --vulnerable` report nothing.

## [0.1.0] - 2026-12-07

First release. Binaries are not code-signed yet (the release workflow signs them once a certificate is provided).

### Changed
- File format registry: 10 extensions (`.acd .l5x .l5k .zap<NN> .stu .sta .zef .xef .cxp .smc2`) verified against public vendor documentation; family labels corrected. `.rss .rsp .mer .apa .smbp .project` remain unverified.
- License changed from MIT to a proprietary, source-available license (all rights reserved). Earlier published versions remain under MIT for those who already obtained them.

### Added
- Review comments now synchronize between installations (sync protocol 2: builds from before this change must be updated on both sides).
- Automatic daily backup schedule editable in the Backups dialog (`GET/PUT /api/backup-schedule`); applies without a restart and is audited. The encryption password stays in the server configuration.
- `scripts/install-linux.sh`: bilingual installation wizard for a Debian/Ubuntu host or LXC container (SQLite or PostgreSQL, systemd service, upgrade, uninstall); checked by `shellcheck` in CI.
- Optional Authenticode signing in the release workflow (secrets `WINDOWS_CERT_PFX`, `WINDOWS_CERT_PASSWORD`); unsigned builds are unchanged. Not exercised yet: no certificate available.
- Browser end-to-end tests (`e2e/`, Playwright) and an `e2e` CI job: first-run setup, hierarchy, upload and download, French switch, audit viewer, password change.
- HTTPS guidance: a wiki page, a Caddy override for Docker Compose (`docker-compose.https.yml`, `deploy/Caddyfile`; not yet run end to end) and a test that the session cookie becomes `Secure` behind a TLS proxy only when forwarded headers are enabled.
- Audit viewer for administrators: filter by action, user and dates, page back through older entries, verify the hash chain and download the filtered trail as CSV (`GET /api/audit` filters, `GET /api/audit.csv`; formula-like cells are neutralized).
- Password management: everyone can change their own password (`POST /api/me/password`; the current password is required and wrong guesses count toward the sign-in lockout); an administrator can reset one (`POST /api/users/{id}/password`), which unlocks the account, forces a new password at next sign-in and ends the person's other sessions. Changing a password ends every other browser session. Migration `PasswordManagement`; backup schema version 6.
- Offline limit for connected installations: after `RungVault:Sync:MaxOfflineDays` (default 90) without contact with the server, the local app answers `423 offline_expired` until it synchronizes; a message explains how to unlock.
- Resumable sync transfers: files above 8 MiB upload in chunks that continue after a network cut and download with byte ranges into a partial file; checksums verified at the end.
- `.rvpack` transfer packages: password-protected export of selected customers and additive, idempotent import (`/api/rvpack/export`, `/api/rvpack/import`), with a Package screen. Resumable sync transfers are still not done.
- Metadata synchronization: renames, device sheets, soft deletes and review states now travel between installations with a field-level three-way merge on the server; clashes on the same field open a conflict that a person settles in the Conflicts screen. Migration `MetadataSync`; backup schema version 5. `.rvpack` and resumable sync transfers are still not done.
- Phase 1 design (`docs/phase-1-design.md`) and conventions (`CLAUDE.md`).
- Skeleton: .NET 10 solution, API, content-addressed disk blob store, EF Core (SQLite/PostgreSQL), React UI with English/French i18n, WebView2 Windows shell, Dockerfile, Docker Compose and CI.
- English primary documentation with a French README (`README.fr.md`).
- Hierarchy (customer, site, zone, panel, device), versioned items with immutable versions (mandatory comment, SHA-256, original name restored on download, idempotent writes), format registry (entries not yet verified against vendor documentation), and the REST endpoints for them.

- Working web UI wired to the API: tree, device sheet, items, upload (dialog and drag and drop), version history with state, download. Desktop host now serves the same API and UI.
- Wiki in `docs/wiki/`.

- Users and roles (administrator, engineering, technician, read-only), Argon2id passwords, lockout, per-customer access, check-out/check-in with forced unlock, append-only hash-chained audit trail, and the sign-in, users and audit screens.

- EF Core migrations for SQLite and PostgreSQL (applied at startup); the whole API test suite also runs on PostgreSQL (CI service container).

- Backup and restore: `.rvbackup` archive (manifest with hashes, neutral JSONL tables, content-addressed files), optional AES-256-GCM encryption, validation before restore, safety copy, transactional replace, portable between SQLite and PostgreSQL, scheduled backups with retention. Backups screen for administrators (create, download, upload, verify, restore with confirmation).

- Resumable chunked uploads (`/api/uploads`) with hash check and automatic resume in the UI; project folders (ZIP) with a safe, never-extracted manifest (traversal, symlink, bomb and duplicate-name protections) and a contents viewer; photos and documents on devices (inline display for raster images only, everything else forced download). Migration `AttachmentsAndUploads`; backup schema version 2 includes attachments.

- Publication pipeline: Inno Setup installer (per-user, English/French), portable zip, `SHA256SUMS`, Docker image on GHCR, and a tag-triggered *Release* workflow that creates a draft GitHub release (version must match the tag). The installer script is compiled in CI. Binaries are not code-signed.

- Connected mode, first slice (see `docs/wiki/Sync.md`): change log, device tokens (revocable, hashed on the server, encrypted locally), synchronization API v1 with per-customer scope enforcement, push/pull with idempotent operations and verified file transfer, both-branches conflict handling with API resolution, offline scope per customer, preview before the first sync, HTTPS-only server address with optional internal CA, protocol version negotiation. Migration `SyncFoundation`; backup schema version 3. Connection and conflict screens added. Metadata edits, `.rvpack` and resumable sync transfers are not done yet.

- Review and handover (see `docs/wiki/Review-and-handover.md`): version states Draft → In review → Approved → In production with enforced transitions and roles, permanent review comments, in-app notifications and optional SMTP e-mail (off unless configured, English and French together), handovers (recipient with access, note, versions, photos and documents, acknowledgement), and a notification, handover, comments and compare screens. Text comparison of two versions of an item (line diff, line endings ignored, binary and over-2 MB files refused). Migration `ReviewAndHandover`; backup schema version 4.

- Editing and deleting: rename customers, sites, panels and items, edit the whole device sheet, and soft-delete (hidden, never erased) with *Edit…* and *Delete…* in the toolbar. Writers edit, engineering deletes; a checked-out item cannot be deleted. Device-sheet values are kept out of the audit trail (field names only).

### Changed (review)
- Setting a version to approved or production now follows the review flow; a draft can no longer jump straight to approved. The state "validated" is displayed as "Approved".

### Fixed
- Audit hash chain verification failed on PostgreSQL because timestamps were hashed at a finer precision than the database stores; timestamps are now truncated to microseconds.

### Known gaps
- Handovers, notifications and lock state stay on one installation by design; restoring a deleted parent does not restore its children automatically.
- Six registry extensions (`.rss .rsp .mer .apa .smbp .project`) are not yet verified against vendor documentation.
- The `systemd` unit written by the Linux installer and the Caddy setup have not been exercised end to end.
