<p align="center">
  <img src="docs/images/rungvault-banner.svg" alt="RungVault: your programs, your versions, your server" width="1200">
</p>

<p align="center"><strong>English</strong> · <a href="README.fr.md">Français</a></p>

<h1 align="center">RungVault</h1>

<p align="center">
  <strong>The self-hosted vault for industrial automation backups.</strong><br>
  PLCs, HMIs, drives and managed switches, from any manufacturer.
</p>

<p align="center">
  <img src="https://img.shields.io/badge/status-early%20development-f2a900" alt="Status: early development">
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-AGPL--3.0-blue" alt="AGPL-3.0 license"></a>
  <img src="https://img.shields.io/badge/Windows-local%20exe-0078d4" alt="Local Windows application">
  <img src="https://img.shields.io/badge/server-Docker-2496ed" alt="Docker server">
</p>

RungVault centralizes the programs and configurations of your industrial equipment. Organize them by customer, site, panel and device, keep every version with its author and the reason for the change, and find the right file when troubleshooting.

> [!NOTE]
> **Version 0.4.0.** The code is now free software under the GNU AGPL v3. 0.3.0 added an install script that sets up Docker, and a customer install from the published image. 0.2.0 added licensing (signed license files, 30-day evaluation, optional online activation, floating seats). First release (0.1.0): the Windows app and the Server edition (Docker, or a Linux host or LXC container with an install wizard) work, with synchronization between installations. The Windows binaries are not code-signed yet and the release has had little real-world use, so treat it as early software. What is delivered and what is not is listed in the [wiki](docs/wiki/Home.md) and the [roadmap](#roadmap). Design: [`docs/phase-1-design.md`](docs/phase-1-design.md).

![RungVault main window](docs/wiki/images/02-main-history.png)

## Planned features

| Need | In RungVault |
| --- | --- |
| **Organize** | Customer → Site → Zone → Panel → Device tree, tags and global search |
| **Version** | Full history, mandatory comment, author, date and SHA-256 hash |
| **Work as a team** | Check-out / check-in, locks, roles and permissions |
| **Transfer** | Drag-and-drop upload and download, multiple files and project folders |
| **Compare** | Differences between versions for text formats (L5X, L5K, XML, configurations) |
| **Document** | Device sheet: make, model, serial number, firmware, IP address, required software, photos and PDFs |
| **Protect the data** | Full backup and restore (database and files), scheduling and integrity checks |
| **Trace** | Audit log of every action |

## A familiar interface

The interface follows classic Windows desktop conventions, in the local app and in the browser: menu bar, toolbar, tree on the left, sortable list on the right, tabbed detail panel (Details, History, Documents, Audit) and a status bar. Light and dark themes. English and French (fr-CA), selectable in the application.

## Two ways to use it

| | **RungVault Local** | **RungVault Server** |
| --- | --- | --- |
| For | One technician and a laptop | A team |
| Installation | Windows executable | Installation script (installs Docker), Docker Compose, or native Linux / LXC |
| Access | Application window | Web browser |
| Database | SQLite | PostgreSQL |
| Offline | Yes | Local network is enough |

### Install the server (Linux)

On a Linux machine or VM, one command installs everything, Docker included if it is missing:

```bash
curl -fsSLO https://github.com/Installation-04/RungVault/releases/latest/download/install-linux.sh
sudo bash install-linux.sh
```

The script is one of the files of each [release](https://github.com/Installation-04/RungVault/releases/latest) (its checksum is in `SHA256SUMS`); read it before running it with root rights. It downloads the published Docker image, so no source code is needed. To pin a version: `sudo bash install-linux.sh --version 0.3.0`. From a checkout of the source (developers), `sudo scripts/install-linux.sh` builds the image locally instead.

The wizard (English or French) asks for the port, the optional domain name for automatic HTTPS, and starts the server with Docker Compose. The default port is **8741**, a port few other programs use; change it with `--port`. In an LXC container it proposes a native `systemd` install instead (`--mode native`). Details, unattended options and uninstall: [Installation](docs/wiki/Installation.md). The installer's Docker path has been checked with `--dry-run` and `shellcheck` only; it has not been run end to end against a Docker daemon yet.

The Windows executable has two modes, changeable at any time:

- **Standalone**: all data stays on the PC.
- **Connected**: a local working copy synchronizes with the company server.

## From the field to the company

1. **Before leaving**, the technician makes the customers or sites they need available offline.
2. **On site**, they browse, add and version backups without a network.
3. **Back online**, they synchronize; the server centralizes the new versions.
4. **The team takes over**: another technician or engineering retrieves the version, comments, approves or sends it back.

| Situation | Behavior |
| --- | --- |
| Two people change the same program | Both versions are kept and the conflict is flagged; nothing is overwritten |
| A technician checks out a program | The check-out is visible to the team after sync |
| Connection lost during a transfer | The transfer resumes where it stopped |
| Handover between colleagues | Handover note, recipient and notification |
| Engineering review | States: draft, in review, approved, in production |
| Lost laptop or departing employee | The device is revoked at the server; the local copy is encrypted |
| No server reachable | Encrypted package export/import between two PCs |

## Compatibility

RungVault accepts **any file type**. The formats below will be recognized and classified automatically (the registry is verified against public vendor documentation before each release).

| Vendor | Example formats |
| --- | --- |
| **Allen-Bradley / Rockwell** | `.ACD` `.L5X` `.L5K` `.RSS` `.RSP` `.MER` `.APA` |
| **Siemens** | TIA Portal archives `.zap*`, compressed STEP 7 projects |
| **Schneider Electric** | `.STU` `.STA` `.ZEF` `.XEF` `.smbp` `.project` |
| **Omron** | `.cxp` `.smc2` |
| **ABB** | Automation Builder projects, Drive Composer parameter backups |
| **Managed switches** | Text configurations `.cfg` `.txt` |
| **Other** | Any file or compressed folder, with manual metadata |

> [!IMPORTANT]
> Recognizing a format does not mean reading its contents. Binary formats are stored intact; opening them requires the vendor's software.

## Roadmap

- [x] **0.1**: organization, device sheets, upload, download and versions (including editing and soft deletion)
- [x] **0.2**: users, roles, check-out/check-in, audit
- [x] **0.3**: backup and restore of the database and files
- [x] **0.4**: Windows executable and Docker server published as `v0.1.0` (binaries are not signed yet)
- [x] **0.5**: connected mode and offline synchronization: change log, device tokens, field-level merge of edits, version conflicts, resumable transfers, `.rvpack` transfer packages (review comments synchronize; handovers, notifications and lock state stay on one installation by design)
- [x] **0.6**: handover, engineering review and notifications (comments synchronize; handovers and notifications stay on the installation where they were made)
- [x] **0.7**: text comparison of versions (generic line diff; no format-aware parsing)
- [x] **Licensing** (`v0.2.0`): signed license files checked offline, 30-day evaluation, Community ceilings, optional online activation, floating (simultaneous sign-in) seats
- [x] **Server install script** (`v0.3.0`): installs Docker if missing, default port 8741, customer install from the published image (not yet run end to end against a Docker daemon)
- [x] **Open source** (`v0.4.0`): the code is under the GNU AGPL v3; license keys sell official builds, updates and support
- [ ] **1.0**: stable release and complete documentation (open: signed binaries, format registry: 6 extensions still unverified)
- [ ] **After 1.0**: scheduled collection from devices (FTP/SFTP, SSH for switches), drift detection

## Principles

- **Your data stays with you.** On your PC or your company server; no cloud service required, no telemetry.
- **Originals are untouchable.** An archived version is never modified.
- **No writing to devices.** RungVault archives files; loading into a device is done with the vendor's tools.

## License

Free software under the [GNU AGPL v3](LICENSE): you may use, study, modify and share it; if you offer a modified version to others over a network, you must publish your changes. A commercial license without these obligations may be available from the copyright holder (see [NOTICE](NOTICE)). How the product itself is licensed (evaluation, Community ceilings, license keys, activation) is in the wiki page *Licensing*. Versions up to 0.1.0 were released under the MIT License.

<sub>RungVault is an independent project, not affiliated with the manufacturers mentioned. Product names and trademarks belong to their respective owners.</sub>
