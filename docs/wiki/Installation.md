# Installation

## Server edition: the installation script (recommended)

On a Linux machine or VM (Debian, Ubuntu and most other distributions for the Docker mode), from a checkout of this repository:

```bash
git clone <repository URL> && cd RungVault
sudo scripts/install-linux.sh
```

The wizard speaks English or French and asks:

1. **Mode**: *Docker* (default; installs Docker with Docker's official script when it is missing, then runs the server with Docker Compose) or *native* (default inside an LXC container; builds the server and installs a `systemd` service, Debian or Ubuntu only).
2. **Port**: **8741** by default, a port few other programs use. `--port N` changes it. The wizard warns when something already listens on it.
3. **Listen address**: `0.0.0.0` (the network) or `127.0.0.1` (this machine only, behind a proxy).
4. **Domain name** (Docker mode, optional): when given, the Caddy proxy of `docker-compose.https.yml` is added and obtains a certificate automatically (ports 80 and 443; the name must resolve to this machine, see [HTTPS](HTTPS.md)).

In Docker mode the script writes `.env` next to `docker-compose.yml` (mode 0600; it holds a generated database password, kept on re-runs), then runs `docker compose up -d --build`. Data lives in the `pgdata` (PostgreSQL) and `blobs` (files) volumes. Open `http://<machine>:8741`: the first screen creates the administrator account (10-character minimum password).

Run the script again to upgrade (first fetch the latest code with `git pull`), or `uninstall`: it stops the containers and keeps the data; `uninstall --purge` also deletes the volumes after a typed confirmation. `--help` lists every option for unattended use, for example `--yes --mode docker --port 8741`, and `--dry-run` only prints what would be done. Back up before an upgrade.

Tested: `--dry-run` in both modes and `shellcheck` (in CI). The Docker path has not been run end to end against a Docker daemon. The native path was tested earlier (build, install, start, upgrade and uninstall with SQLite, and with a local PostgreSQL) on Debian-family Linux without `systemd`; its `systemd` unit has not been run end to end.

### For customers: without the source code

When the script is not next to the source code, the Docker mode downloads the published Docker image instead of building it, and the native mode (default in an LXC container) downloads the prebuilt server archive of the release (`RungVault-linux-x64.tar.gz` or `-arm64`), checks it against `SHA256SUMS` and installs it; no compiler is installed. Download `install-linux.sh` from the release page (it is one of the release files, covered by `SHA256SUMS`), then:

```bash
sudo bash install-linux.sh                     # latest stable version
sudo bash install-linux.sh --version 0.2.0     # a specific version
```

It writes `docker-compose.yml`, `.env` and, with a domain name, the Caddy files in `/opt/rungvault` (`--install-dir` changes it), then runs `docker compose pull` and `up -d`. Upgrade by running it again (it pulls the newest image for the tag in `.env`; edit `RV_VERSION` there to move to another version). The image is `ghcr.io/installation-04/rungvault`; for the customer to pull it without signing in, the package must be public (see [Publishing the image](#publishing-the-docker-image-maintainers)).

## Updating

**From the web interface** (administrators): **Help > Check for updates…**, then **Check now**. Nothing is sent until you click: the application asks the project's public release list (`api.github.com`) for the latest version and sends nothing about you or the installation. If a newer version exists you see its release notes, and then:

- **Linux install made with the script (native mode with `systemd`)**: **Update now**. The application only writes the wanted version into a request file; a root-owned `systemd` path unit (`rungvault-update.path`) notices it and runs the installed copy of the script (`apply-request`), which accepts nothing but a plain `x.y.z`, downloads that release, checks it against `SHA256SUMS`, keeps the previous program in `app.prev` and restarts the service. The window waits for the new version, then offers to reload. The update service is installed by the script from the version that introduces it: an installation made earlier needs one `sudo bash install-linux.sh upgrade` first.
- **Windows app**: a link to the installer; run it over the current installation (your data is in `%LocalAppData%\RungVault` and is not touched).
- **Docker, or any other installation**: the window shows the command to run (`sudo bash install-linux.sh upgrade`, or `docker compose pull && docker compose up -d` for a Compose installation).

**From the command line**: `sudo bash install-linux.sh upgrade` (native or Docker image mode). Both ways keep the data.

The check can be turned off for offline sites with `RungVault:Update:Url` set to an empty value (see [Configuration](Configuration.md)). Releases are not code-signed yet: the downloaded files are verified against the `SHA256SUMS` published with the release, which protects against a damaged download, not against a compromised release.

## Server edition (Docker Compose by hand)

1. Create a `.env` file next to `docker-compose.yml` containing `DB_PASSWORD=<choose a password>` (never commit it). Optionally `RV_PORT=<port>` (default **8741**) and `RV_BIND=<address>` (default `0.0.0.0`).
2. `docker compose up -d --build`
3. Open <http://localhost:8741>.

Data lives in the `pgdata` (PostgreSQL) and `blobs` (files) volumes.

> On first start the browser asks you to create the administrator account (10-character minimum password). Serve it over HTTPS before exposing it beyond a trusted network: see [HTTPS](HTTPS.md) (the session cookie is not marked Secure on plain HTTP, and a ready-made Caddy setup is included).

## Server edition: native install options

The same script with `--mode native` (Debian or Ubuntu host, VM or LXC container such as Proxmox, Incus, LXD) installs the server (built from the checkout, or the prebuilt release archive when the script is alone) as a hardened `systemd` service. It asks for the install and data folders, the database (SQLite, a local PostgreSQL that it installs and provisions, or an existing PostgreSQL), whether an HTTPS reverse proxy sits in front, and the listen address and port. It installs the missing build tools (.NET SDK 10, Node.js 22, downloaded to a temporary folder and removed afterwards; the Node.js archive is checked against its published SHA-256), publishes a self-contained build, creates an unprivileged `rungvault` user and writes `/etc/rungvault/rungvault.env` (readable by root and the service only; it holds the database password). Internet access is needed while it runs; the installed service needs none. An upgrade keeps the previous program in `app.prev`; `uninstall` keeps the data folder and the database, `uninstall --purge` also deletes the data folder after a typed confirmation.

## Windows app (Local edition)

The CI builds a self-contained `win-x64` publish folder (artifact `rungvault-win-x64`). It runs a local host on 127.0.0.1 inside a WebView2 window and stores data in `%LOCALAPPDATA%\RungVault` (SQLite + `blobs`). Requires the WebView2 runtime (included with current Windows 10/11). 

Tagged releases (`vX.Y.Z`, or a pre-release such as `vX.Y.Z-rc.1`, which is marked as a pre-release) are built by the *Release* workflow as a **draft** GitHub release containing:

- `RungVault-X.Y.Z-win-x64-setup.exe`: per-user installer (no administrator rights needed), English/French. Uninstalling never deletes your data folder.
- `RungVault-X.Y.Z-win-x64-portable.zip`: unzip anywhere and run `RungVault.exe`; nothing is written outside `%LOCALAPPDATA%\RungVault`.
- `SHA256SUMS`: verify with `sha256sum -c SHA256SUMS` (Linux/macOS) or `Get-FileHash` (PowerShell).
- Docker image `ghcr.io/<owner>/rungvault:X.Y.Z` (the Server edition).

The binaries are **not code-signed** yet (the release workflow signs them as soon as a maintainer provides a certificate, see below), so Windows SmartScreen may warn on first launch; check the checksum before running. Get the files from the **Releases** page of the repository, or build from source.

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

## Publishing the Docker image (maintainers)
The *Release* workflow builds the image and pushes `ghcr.io/<owner>/rungvault:X.Y.Z` (and `latest` for a stable release). A package starts private. To let customers pull it without an account, open the package on GitHub (**Packages > rungvault > Package settings > Change visibility > Public**). This is a one-time step; it does not expose the source code, only the compiled image. The image contains the compiled application, not the repository.

## Publishing a release (maintainers)
Pushing the tag `vX.Y.Z` (or the branch `release/vX.Y.Z`) builds a **draft** release. To publish it, either run **Actions > Publish release** and enter the version, or `scripts/publish-release.sh X.Y.Z` with the GitHub CLI. Both check that the installer, the portable zip and `SHA256SUMS` are attached, then publish; a version with a suffix (`0.2.0-rc.1`) is published as a pre-release.
