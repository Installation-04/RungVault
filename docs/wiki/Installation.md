# Installation

## Server edition (Docker Compose)

1. Create a `.env` file next to `docker-compose.yml` containing `DB_PASSWORD=<choose a password>` (never commit it).
2. `docker compose up -d --build`
3. Open <http://localhost:8080>.

Data lives in the `pgdata` (PostgreSQL) and `blobs` (files) volumes.

> On first start the browser asks you to create the administrator account (10-character minimum password). Serve it over HTTPS before exposing it beyond a trusted network: see [HTTPS](HTTPS.md) (the session cookie is not marked Secure on plain HTTP, and a ready-made Caddy setup is included).

## Server edition on a Linux host or LXC container (wizard)

For a Debian or Ubuntu host, VM or LXC container (Proxmox, Incus, LXD) where Docker is not wanted, a wizard builds the server from a checkout of this repository and installs it as a `systemd` service:

```bash
git clone <this repository> && cd RungVault
sudo scripts/install-linux.sh
```

It asks, in English or French, for the install and data folders, the database (SQLite, a local PostgreSQL that it installs and provisions, or an existing PostgreSQL), whether an HTTPS reverse proxy sits in front, and the listen address and port. It installs the missing build tools (.NET SDK 10, Node.js 22, downloaded to a temporary folder and removed afterwards, the Node.js archive is checked against its published SHA-256), publishes a self-contained build, creates an unprivileged `rungvault` user, writes `/etc/rungvault/rungvault.env` (readable by root and the service only; it holds the database password), and starts a hardened `rungvault.service`. Internet access is needed while it runs; the installed service needs none.

Run it again to upgrade (the previous program is kept in `app.prev`), or `--help` for every option for unattended use (`--yes --db sqlite --port 8080 ...`, `--dry-run`). `uninstall` keeps the data folder and the database; `uninstall --purge` also deletes the data folder after a typed confirmation. Back up the data folder (or use the encrypted backup in the application) before an upgrade.

Tested: build, install, start, upgrade and uninstall with SQLite, and the local PostgreSQL path (role and database created, migrations applied, service answering), on Debian-family Linux without `systemd`. The `systemd` unit is written but has not been run end to end. It is not run in CI beyond `shellcheck`.

## Windows app (Local edition)

The CI builds a self-contained `win-x64` publish folder (artifact `rungvault-win-x64`). It runs a local host on 127.0.0.1 inside a WebView2 window and stores data in `%LOCALAPPDATA%\RungVault` (SQLite + `blobs`). Requires the WebView2 runtime (included with current Windows 10/11). 

Tagged releases (`vX.Y.Z`, or a pre-release such as `vX.Y.Z-rc.1`, which is marked as a pre-release) are built by the *Release* workflow as a **draft** GitHub release containing:

- `RungVault-X.Y.Z-win-x64-setup.exe`: per-user installer (no administrator rights needed), English/French. Uninstalling never deletes your data folder.
- `RungVault-X.Y.Z-win-x64-portable.zip`: unzip anywhere and run `RungVault.exe`; nothing is written outside `%LOCALAPPDATA%\RungVault`.
- `SHA256SUMS`: verify with `sha256sum -c SHA256SUMS` (Linux/macOS) or `Get-FileHash` (PowerShell).
- Docker image `ghcr.io/<owner>/rungvault:X.Y.Z` (the Server edition).

The binaries are **not code-signed** yet (the release workflow signs them as soon as a maintainer provides a certificate, see below), so Windows SmartScreen may warn on first launch; check the checksum before running. No release has been published yet: until then, use the CI artifact or build from source.

## From source

Requirements: .NET 10 SDK, Node 22.

```bash
cd web && npm ci && npm run build && cd ..
cp -r web/dist src/RungVault.Api/wwwroot
RungVault__DataDir=./data ASPNETCORE_URLS=http://127.0.0.1:5080 \
  dotnet run --no-launch-profile --project src/RungVault.Api
```

Open <http://127.0.0.1:5080>. For UI development run `npm run dev` in `web/` (proxies `/api` to port 5080).

## Code signing (maintainers)
The release workflow signs `RungVault.exe` and the installer with Authenticode when two repository secrets exist: `WINDOWS_CERT_PFX` (the certificate as a base64-encoded `.pfx`) and `WINDOWS_CERT_PASSWORD`. Signatures are timestamped and verified (`scripts/sign.ps1`). Without the secrets the build still succeeds and the files stay unsigned. No certificate is stored in the repository. This path has not been exercised yet because no certificate has been supplied.

## Publishing a release (maintainers)
Pushing the tag `vX.Y.Z` (or the branch `release/vX.Y.Z`) builds a **draft** release. To publish it, either run **Actions > Publish release** and enter the version, or `scripts/publish-release.sh X.Y.Z` with the GitHub CLI. Both check that the installer, the portable zip and `SHA256SUMS` are attached, then publish; a version with a suffix (`0.2.0-rc.1`) is published as a pre-release.
