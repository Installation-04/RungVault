#!/usr/bin/env bash
# RungVault server installer. A step-by-step wizard sets the server up from this source checkout, in one of two ways:
#   docker  (default on a host or VM) installs Docker when it is missing, then runs the server with Docker Compose.
#           From a checkout of the source it builds the image; without the source (customers) it pulls the published image;
#   native  (default in an LXC container) builds the server and installs it as a systemd service (Debian or Ubuntu).
# The default port is 8741, a port few other programs use (change it with --port).
#
#   sudo scripts/install-linux.sh               interactive wizard (install, or upgrade when already installed)
#   sudo scripts/install-linux.sh --help        every option, for unattended use
#
# Needs Internet access while it runs (Docker or the .NET SDK and Node.js if missing, NuGet and npm packages, images).
# The installed service itself needs none and sends no telemetry.
set -Eeuo pipefail

SRC_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
CONF_DIR=/etc/rungvault
CONF_FILE=$CONF_DIR/install.conf
ENV_FILE=$CONF_DIR/rungvault.env
UNIT=/etc/systemd/system/rungvault.service
UPDATE_UNIT=/etc/systemd/system/rungvault-update.service
UPDATE_PATH=/etc/systemd/system/rungvault-update.path
SELF="${BASH_SOURCE[0]:-}"
SVC_USER=rungvault

# ---- settings (flags, or answers from the wizard) ---------------------------------------------------------------
ACTION=""
LANG_UI=""
YES=0
DRY=0
PURGE=0
NO_START=0
INSTALL_DIR=""
DATA_DIR=""
PORT=""
BIND=""
MODE=""
HTTPS_HOST=""
IMAGE=""
IMG_VERSION=""
IMAGE_MODE=0
DOCKER_DIR=""
DEFAULT_IMAGE=ghcr.io/installation-04/rungvault
DB=""
PG_CONN=""
PROXY=""

# ---- messages (English and French) ------------------------------------------------------------------------------
t() {
  local key=$1
  if [ "$LANG_UI" = fr ]; then
    case $key in
      title) echo "Assistant d'installation de RungVault (serveur)";;
      need_root) echo "Exécutez ce script en root (sudo).";;
      need_apt) echo "Le mode natif gère Debian et Ubuntu (apt). Sur une autre distribution, utilisez --mode docker.";;
      need_curl) echo "curl est requis pour installer Docker: installez-le puis relancez.";;
      docker_have) echo "Docker est déjà installé.";;
      docker_fail) echo "Docker n'a pas pu être installé. Voir https://docs.docker.com/engine/install/ puis relancez.";;
      step_docker) echo "Docker";;
      step_compose) echo "Démarrage avec Docker Compose (la première fois, la compilation prend quelques minutes)";;
      q_mode) echo "Mode: [1] Docker (recommandé, installe Docker au besoin)  [2] directement sur cette machine (service systemd)";;
      q_host) echo "Nom de domaine pour HTTPS automatique avec Caddy (laisser vide = HTTP seulement)";;
      s_mode) echo "Mode";;
      port_busy) echo "Attention: le port %s semble déjà utilisé sur cette machine. Choisissez-en un autre avec --port.";;
      gitpull) echo "Mise à jour: récupérez d'abord la dernière version du code (git pull).";;
      purge_vol) echo "les volumes Docker (base et fichiers)";;
      docker_open) echo "Le serveur démarre. Compte administrateur: premier écran du navigateur.";;
      docker_health_fail) echo "Le serveur ne répond pas. Voir: docker compose logs app";;
      img_mode) echo "Aucune copie du code ici: l'image Docker publiée sera téléchargée (%s).";;
      step_pull) echo "Téléchargement de l'image Docker";;
      need_src) echo "Lancez le script depuis une copie du dépôt (web/ et src/ introuvables).";;
      step_fetch) echo "Téléchargement de RungVault";;
      fetch_fail) echo "Téléchargement impossible : %s";;
      sum_fail) echo "Somme de contrôle invalide pour %s";;
      need_tty) echo "Aucun terminal interactif: relancez avec --yes et les options voulues (voir --help).";;
      lxc) echo "Conteneur détecté: le mode natif est proposé par défaut (Docker dans un conteneur LXC demande une configuration particulière).";;
      found) echo "Une installation existe déjà (%s).";;
      q_action) echo "Que faire? [u] mettre à jour  [r] réinstaller/reconfigurer  [d] désinstaller  [q] quitter";;
      q_dir) echo "Dossier d'installation";;
      q_data) echo "Dossier des données (fichiers, clés, base SQLite)";;
      q_db) echo "Base de données: [1] SQLite (simple, un seul serveur)  [2] PostgreSQL local (installé ici)  [3] PostgreSQL existant";;
      q_conn) echo "Chaîne de connexion PostgreSQL (ex. Host=db;Database=rungvault;Username=rungvault;Password=...)";;
      q_proxy) echo "Un proxy inverse HTTPS (Caddy, nginx...) sera-t-il placé devant? [o/N]";;
      q_bind) echo "Adresse d'écoute (127.0.0.1 = local seulement, 0.0.0.0 = réseau)";;
      q_port) echo "Port";;
      q_ok) echo "Continuer avec ces choix? [O/n]";;
      summary) echo "Résumé";;
      s_dir) echo "Installation";;
      s_data) echo "Données";;
      s_db) echo "Base";;
      s_listen) echo "Écoute";;
      s_proxy) echo "Proxy HTTPS";;
      step_pkgs) echo "Paquets système";;
      step_tool) echo "Outils de compilation (.NET SDK, Node.js)";;
      step_build) echo "Compilation de RungVault (quelques minutes)";;
      step_db) echo "Base de données PostgreSQL locale";;
      step_install) echo "Installation des fichiers et du service";;
      step_start) echo "Démarrage du service";;
      step_stop) echo "Arrêt du service";;
      done_) echo "Terminé.";;
      open) echo "Ouvrez %s dans un navigateur: le premier écran crée le compte administrateur (mot de passe d'au moins 10 caractères).";;
      https) echo "Servez l'application en HTTPS avant de l'exposer au-delà d'un réseau de confiance (docs/wiki/HTTPS.md).";;
      nosystemd) echo "systemd est absent: le service n'a pas été créé. Lancez manuellement: %s";;
      health_fail) echo "Le service ne répond pas. Voir: journalctl -u rungvault -e";;
      removed) echo "Service et programme supprimés. Les données sont conservées dans %s (et la base PostgreSQL, s'il y en a une).";;
      purged) echo "Dossier de données supprimé: %s (une base PostgreSQL éventuelle n'est pas touchée).";;
      purge_ask) echo "Tapez SUPPRIMER pour effacer définitivement %s";;
      purge_word) echo "SUPPRIMER";;
      bad_opt) echo "Option inconnue: %s";;
      bad_val) echo "Valeur invalide pour %s";;
      dry) echo "[simulation] %s";;
    esac
  else
    case $key in
      title) echo "RungVault server installation wizard";;
      need_root) echo "Run this script as root (sudo).";;
      need_apt) echo "Native mode supports Debian and Ubuntu (apt). On another distribution use --mode docker.";;
      need_curl) echo "curl is required to install Docker: install it and run again.";;
      docker_have) echo "Docker is already installed.";;
      docker_fail) echo "Docker could not be installed. See https://docs.docker.com/engine/install/ and run again.";;
      step_docker) echo "Docker";;
      step_compose) echo "Starting with Docker Compose (the first time, the build takes a few minutes)";;
      q_mode) echo "Mode: [1] Docker (recommended, installs Docker if missing)  [2] directly on this machine (systemd service)";;
      q_host) echo "Domain name for automatic HTTPS with Caddy (leave empty = plain HTTP only)";;
      s_mode) echo "Mode";;
      port_busy) echo "Warning: port %s seems to be in use on this machine already. Pick another one with --port.";;
      gitpull) echo "Upgrading: first fetch the latest code (git pull).";;
      purge_vol) echo "the Docker volumes (database and files)";;
      docker_open) echo "The server is starting. Administrator account: first screen of the browser.";;
      docker_health_fail) echo "The server does not answer. See: docker compose logs app";;
      img_mode) echo "No source code here: the published Docker image will be downloaded (%s).";;
      step_pull) echo "Downloading the Docker image";;
      need_src) echo "Run the script from a checkout of the repository (web/ and src/ not found).";;
      step_fetch) echo "Downloading RungVault";;
      fetch_fail) echo "Download failed: %s";;
      sum_fail) echo "Invalid checksum for %s";;
      need_tty) echo "No interactive terminal: run again with --yes and the options you need (see --help).";;
      lxc) echo "Container detected: native mode is the default (Docker inside an LXC container needs special setup).";;
      found) echo "An installation already exists (%s).";;
      q_action) echo "What now? [u] upgrade  [r] reinstall/reconfigure  [d] uninstall  [q] quit";;
      q_dir) echo "Installation folder";;
      q_data) echo "Data folder (files, keys, SQLite database)";;
      q_db) echo "Database: [1] SQLite (simple, a single server)  [2] local PostgreSQL (installed here)  [3] existing PostgreSQL";;
      q_conn) echo "PostgreSQL connection string (e.g. Host=db;Database=rungvault;Username=rungvault;Password=...)";;
      q_proxy) echo "Will an HTTPS reverse proxy (Caddy, nginx...) sit in front? [y/N]";;
      q_bind) echo "Listen address (127.0.0.1 = this machine only, 0.0.0.0 = network)";;
      q_port) echo "Port";;
      q_ok) echo "Continue with these choices? [Y/n]";;
      summary) echo "Summary";;
      s_dir) echo "Install";;
      s_data) echo "Data";;
      s_db) echo "Database";;
      s_listen) echo "Listen";;
      s_proxy) echo "HTTPS proxy";;
      step_pkgs) echo "System packages";;
      step_tool) echo "Build tools (.NET SDK, Node.js)";;
      step_build) echo "Building RungVault (a few minutes)";;
      step_db) echo "Local PostgreSQL database";;
      step_install) echo "Installing files and service";;
      step_start) echo "Starting the service";;
      step_stop) echo "Stopping the service";;
      done_) echo "Done.";;
      open) echo "Open %s in a browser: the first screen creates the administrator account (password of at least 10 characters).";;
      https) echo "Serve the application over HTTPS before exposing it beyond a trusted network (docs/wiki/HTTPS.md).";;
      nosystemd) echo "systemd is not available: no service was created. Start it manually with: %s";;
      health_fail) echo "The service does not answer. See: journalctl -u rungvault -e";;
      removed) echo "Service and program removed. Data is kept in %s (and in the PostgreSQL database, if any).";;
      purged) echo "Data folder deleted: %s (a PostgreSQL database, if any, is untouched).";;
      purge_ask) echo "Type DELETE to permanently erase %s";;
      purge_word) echo "DELETE";;
      bad_opt) echo "Unknown option: %s";;
      bad_val) echo "Invalid value for %s";;
      dry) echo "[dry run] %s";;
    esac
  fi
}

say()  { printf '%s\n' "$*"; }
# shellcheck disable=SC2059  # the format string comes from t(), never from user input
tf()   { printf "$(t "$1")\n" "${@:2}"; }
step() { printf '\n==> %s\n' "$(t "$1")"; }
die()  { printf 'error: %s\n' "$*" >&2; exit 1; }
# Runs a command, or only prints it with --dry-run.
run() {
  if [ "$DRY" = 1 ]; then
    # shellcheck disable=SC2059
    printf "$(t dry)\n" "$*"
  else
    "$@"
  fi
}

usage() {
  cat <<'EOF'
RungVault server installer (Docker by default; native systemd service on Debian/Ubuntu or in an LXC container)

Usage: sudo scripts/install-linux.sh [action] [options]

Actions (default: the wizard, which also offers an upgrade when already installed):
  install | upgrade | uninstall

Options (for unattended use; any value you omit is asked by the wizard, or defaulted with --yes):
  --yes                  never ask; use defaults for everything not given
  --lang en|fr           language of the wizard (default: from the system language)
  --mode docker|native   docker: installs Docker if missing, runs Docker Compose (default)
                         native: builds and installs a systemd service (default inside an LXC container)
  --image NAME           docker mode: image to download instead of building (default ghcr.io/installation-04/rungvault)
  --version TAG          docker mode with an image: version tag (default latest, for example 0.2.0)
  --https-host NAME      docker mode: automatic HTTPS for this domain with Caddy (ports 80 and 443; needs a public name)
  --install-dir DIR      native mode; default /opt/rungvault
  --data-dir DIR         native mode; default /var/lib/rungvault
  --db sqlite|local-postgres|external   native mode (Docker mode always uses its own PostgreSQL)
  --pg-conn STRING       PostgreSQL connection string, with --db external
  --bind ADDRESS         default 0.0.0.0 (127.0.0.1 behind a proxy)
  --port N               default 8741
  --proxy yes|no         a reverse proxy terminates HTTPS in front (trusts X-Forwarded-* headers)
  --no-start             install but do not start the service
  --purge                with uninstall: also delete the data folder (asks for confirmation unless --yes)
  --dry-run              print what would be done
  -h, --help
EOF
}

# ---- argument parsing -------------------------------------------------------------------------------------------
while [ $# -gt 0 ]; do
  case $1 in
    install|upgrade|uninstall|apply-request) ACTION=$1;;
    --yes|-y) YES=1;;
    --lang) LANG_UI=${2:-}; shift;;
    --mode) MODE=${2:-}; shift;;
    --https-host) HTTPS_HOST=${2:-}; shift;;
    --image) IMAGE=${2:-}; shift;;
    --version) IMG_VERSION=${2:-}; shift;;
    --install-dir) INSTALL_DIR=${2:-}; shift;;
    --data-dir) DATA_DIR=${2:-}; shift;;
    --db) DB=${2:-}; shift;;
    --pg-conn) PG_CONN=${2:-}; shift;;
    --bind) BIND=${2:-}; shift;;
    --port) PORT=${2:-}; shift;;
    --proxy) PROXY=${2:-}; shift;;
    --no-start) NO_START=1;;
    --purge) PURGE=1;;
    --dry-run) DRY=1;;
    -h|--help) usage; exit 0;;
    *) LANG_UI=${LANG_UI:-en}; tf bad_opt "$1" >&2; exit 2;;
  esac
  shift
done

if [ -z "$LANG_UI" ]; then
  case "${LC_ALL:-${LANG:-en}}" in fr*) LANG_UI=fr;; *) LANG_UI=en;; esac
fi
case $LANG_UI in en|fr) ;; *) die "--lang: en or fr";; esac
case $MODE in ""|docker|native) ;; *) die "--mode: docker or native";; esac

# ---- helpers ----------------------------------------------------------------------------------------------------
# ask VAR "prompt key" default : keeps a preset value, otherwise asks (or takes the default with --yes).
ask() {
  local var=$1 key=$2 def=$3 answer
  if [ -n "${!var}" ]; then return; fi
  if [ "$YES" = 1 ]; then printf -v "$var" '%s' "$def"; return; fi
  read -r -p "$(t "$key") [$def]: " answer
  printf -v "$var" '%s' "${answer:-$def}"
}

# shellcheck disable=SC1090
load_conf() { if [ -f "$CONF_FILE" ]; then set -a; . "$CONF_FILE"; set +a; fi; }

detect_arch() {
  case "$(uname -m)" in
    x86_64) RID=linux-x64; NODE_ARCH=x64;;
    aarch64) RID=linux-arm64; NODE_ARCH=arm64;;
    *) die "unsupported architecture: $(uname -m)";;
  esac
}

preflight() {
  [ "$(id -u)" = 0 ] || die "$(t need_root)"
  IN_CONTAINER=0
  if command -v systemd-detect-virt >/dev/null && systemd-detect-virt --container -q 2>/dev/null; then IN_CONTAINER=1; say "$(t lxc)"; fi
}

# Without the source tree (script downloaded alone), the native mode installs the prebuilt release.
PREBUILT=0
[ -f "$SRC_DIR/web/package.json" ] || PREBUILT=1
require_src() { [ "$PREBUILT" = 1 ] && return 0; if [ ! -f "$SRC_DIR/web/package.json" ] || [ ! -d "$SRC_DIR/src/RungVault.Api" ]; then die "$(t need_src)"; fi; }
require_apt() { require_src; command -v apt-get >/dev/null || die "$(t need_apt)"; detect_arch; }

# Warns when something already listens on the port (never blocks: a reinstall keeps its own port).
check_port() {
  if command -v ss >/dev/null 2>&1 && ss -ltnH "sport = :$PORT" 2>/dev/null | grep -q .; then tf port_busy "$PORT"; fi
}

have_systemd() { [ -d /run/systemd/system ]; }

apt_install() { run env DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends "$@"; }

# ---- wizard -----------------------------------------------------------------------------------------------------
wizard() {
  say ""; say "=== $(t title) ==="; say ""
  if [ "$YES" = 0 ] && [ ! -t 0 ]; then die "$(t need_tty)"; fi

  if [ -z "$MODE" ]; then
    local m=1
    [ "$IN_CONTAINER" = 1 ] && m=2
    if [ "$YES" = 0 ]; then read -r -p "$(t q_mode) [$m]: " m2; m=${m2:-$m}; fi
    case $m in 2) MODE=native;; *) MODE=docker;; esac
  fi

  if [ "$MODE" = docker ]; then
    if [ -n "$IMAGE" ] || [ ! -f "$SRC_DIR/web/package.json" ] || [ ! -f "$SRC_DIR/docker-compose.yml" ]; then
      IMAGE_MODE=1
      IMAGE=${IMAGE:-$DEFAULT_IMAGE}
      IMG_VERSION=${IMG_VERSION:-latest}
      DOCKER_DIR=${INSTALL_DIR:-/opt/rungvault}
      tf img_mode "$IMAGE:$IMG_VERSION"
    else
      DOCKER_DIR=$SRC_DIR
    fi
    ask PORT q_port 8741
    case $PORT in ''|*[!0-9]*) die "$(t bad_val) --port";; esac
    if [ -z "$HTTPS_HOST" ] && [ "$YES" = 0 ]; then read -r -p "$(t q_host): " HTTPS_HOST; fi
    ask BIND q_bind 0.0.0.0
    check_port
    say ""; say "$(t summary):"
    printf '  %-14s %s\n' "$(t s_mode)" "docker" "$(t s_listen)" "$BIND:$PORT" "$(t s_proxy)" "${HTTPS_HOST:-no}"
    if [ "$YES" = 0 ]; then
      local ok
      read -r -p "$(t q_ok) " ok
      case ${ok:-y} in n|N|non|no) exit 0;; esac
    fi
    return
  fi
  require_apt

  ask INSTALL_DIR q_dir /opt/rungvault
  ask DATA_DIR q_data /var/lib/rungvault

  if [ -z "$DB" ]; then
    local c
    if [ "$YES" = 1 ]; then c=1; else read -r -p "$(t q_db) [1]: " c; fi
    case ${c:-1} in 2) DB=local-postgres;; 3) DB=external;; *) DB=sqlite;; esac
  fi
  case $DB in sqlite|local-postgres|external) ;; *) die "$(t bad_val) --db";; esac
  if [ "$DB" = external ]; then
    ask PG_CONN q_conn "Host=localhost;Database=rungvault;Username=rungvault;Password=CHANGE-ME"
  fi

  if [ -z "$PROXY" ]; then
    local p=n
    if [ "$YES" = 0 ]; then read -r -p "$(t q_proxy): " p; fi
    case ${p:-n} in y|Y|o|O|yes|oui) PROXY=yes;; *) PROXY=no;; esac
  fi
  case $PROXY in yes|no) ;; *) die "$(t bad_val) --proxy";; esac

  local bind_default=0.0.0.0
  [ "$PROXY" = yes ] && bind_default=127.0.0.1
  ask BIND q_bind "$bind_default"
  ask PORT q_port 8741
  check_port
  case $PORT in ''|*[!0-9]*) die "$(t bad_val) --port";; esac

  say ""; say "$(t summary):"
  printf '  %-14s %s\n' "$(t s_dir)" "$INSTALL_DIR" "$(t s_data)" "$DATA_DIR" "$(t s_db)" "$DB" \
    "$(t s_listen)" "$BIND:$PORT" "$(t s_proxy)" "$PROXY"
  if [ "$YES" = 0 ]; then
    local ok
    read -r -p "$(t q_ok) " ok
    case ${ok:-y} in n|N|non|no) exit 0;; esac
  fi
}

# ---- toolchain and build ----------------------------------------------------------------------------------------
WORK=""
cleanup() { if [ -n "$WORK" ] && [ -d "$WORK" ]; then rm -rf "$WORK"; fi; }
trap cleanup EXIT

ensure_toolchain() {
  step step_tool
  run apt-get update -qq
  apt_install ca-certificates curl tar xz-utils openssl
  # The self-contained server still needs ICU for globalization.
  local icu
  icu=$(apt-cache search --names-only '^libicu[0-9]+$' 2>/dev/null | awk '{print $1}' | sort -V | tail -1 || true)
  [ -n "$icu" ] && apt_install "$icu"

  [ "$DRY" = 1 ] && return
  WORK=$(mktemp -d)
  [ "$PREBUILT" = 1 ] && return 0
  export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1

  if ! { command -v dotnet >/dev/null && dotnet --list-sdks | grep -q '^10\.'; }; then
    say ".NET SDK 10 -> $WORK/dotnet"
    curl -fsSL https://dot.net/v1/dotnet-install.sh -o "$WORK/dotnet-install.sh"
    bash "$WORK/dotnet-install.sh" --channel 10.0 --install-dir "$WORK/dotnet" --no-path
    export DOTNET_ROOT="$WORK/dotnet" PATH="$WORK/dotnet:$PATH"
  fi

  local nodev=0
  command -v node >/dev/null && nodev=$(node -p 'process.versions.node.split(".")[0]')
  if [ "$nodev" -lt 22 ]; then
    say "Node.js 22 -> $WORK/node"
    local base=https://nodejs.org/dist/latest-v22.x file
    curl -fsSL "$base/SHASUMS256.txt" -o "$WORK/SHASUMS256.txt"
    file=$(awk -v a="linux-$NODE_ARCH.tar.xz" '$2 ~ a"$" {print $2}' "$WORK/SHASUMS256.txt" | head -1)
    [ -n "$file" ] || die "Node.js archive not found for $NODE_ARCH"
    curl -fsSL "$base/$file" -o "$WORK/$file"
    (cd "$WORK" && grep " $file\$" SHASUMS256.txt | sha256sum -c -)
    mkdir "$WORK/node" && tar -xJf "$WORK/$file" -C "$WORK/node" --strip-components=1
    export PATH="$WORK/node/bin:$PATH"
  fi
}

# Downloads and verifies the prebuilt server for this architecture into $WORK/publish.
fetch_release() {
  step step_fetch
  local base asset
  if [ -n "${RV_RELEASE_URL:-}" ]; then base=$RV_RELEASE_URL
  elif [ -n "$IMG_VERSION" ] && [ "$IMG_VERSION" != latest ]; then base=https://github.com/Installation-04/RungVault/releases/download/v${IMG_VERSION#v}
  else base=https://github.com/Installation-04/RungVault/releases/latest/download; fi
  asset=RungVault-$RID.tar.gz
  [ "$DRY" = 1 ] && { run "download $base/$asset and verify it with SHA256SUMS"; return; }
  curl -fsSL "$base/SHA256SUMS" -o "$WORK/SHA256SUMS" || die "$(tf fetch_fail "$base/SHA256SUMS")"
  curl -fsSL "$base/$asset" -o "$WORK/$asset" || die "$(tf fetch_fail "$base/$asset")"
  (cd "$WORK" && grep " $asset\$" SHA256SUMS | sha256sum -c - >/dev/null) || die "$(tf sum_fail "$asset")"
  mkdir -p "$WORK/publish" && tar -xzf "$WORK/$asset" -C "$WORK/publish"
  [ -f "$WORK/publish/RungVault.Api" ] || die "$(tf fetch_fail "$asset")"
  # The release's own copy of this script (kept next to the program so that updates started from the web interface use it).
  if curl -fsSL "$base/install-linux.sh" -o "$WORK/install-linux.sh" 2>/dev/null \
     && (cd "$WORK" && grep " install-linux.sh\$" SHA256SUMS | sha256sum -c - >/dev/null 2>&1); then :; else rm -f "$WORK/install-linux.sh"; fi
}

# Prebuilt release or build from the source tree.
get_program() { if [ "$PREBUILT" = 1 ]; then fetch_release; else build; fi; }

build() {
  step step_build
  [ "$DRY" = 1 ] && { run "dotnet publish src/RungVault.Api (self-contained, $RID) + npm run build"; return; }
  (cd "$SRC_DIR/web" && npm ci --no-audit --no-fund && npm run build)
  dotnet publish "$SRC_DIR/src/RungVault.Api" -c Release -r "$RID" --self-contained -o "$WORK/publish" --nologo
  rm -rf "$WORK/publish/wwwroot"
  cp -r "$SRC_DIR/web/dist" "$WORK/publish/wwwroot"
}

# ---- database ---------------------------------------------------------------------------------------------------
setup_postgres() {
  step step_db
  apt_install postgresql
  [ "$DRY" = 1 ] && { PG_CONN="Host=127.0.0.1;Database=rungvault;Username=rungvault;Password=<generated>"; return; }
  if have_systemd; then
    systemctl enable --now postgresql >/dev/null 2>&1 || true
  elif command -v pg_lsclusters >/dev/null; then
    # No systemd (a minimal container): start the clusters Debian created.
    pg_lsclusters -h | while read -r ver name _; do pg_ctlcluster "$ver" "$name" start 2>/dev/null || true; done
  fi
  # The cluster may need a moment before it accepts connections.
  for _ in $(seq 1 20); do runuser -u postgres -- psql -tAc 'SELECT 1' >/dev/null 2>&1 && break; sleep 1; done
  # Reuse the password of an earlier run so that a reconfiguration does not lock the service out.
  local pw=""
  if [ -f "$ENV_FILE" ]; then
    pw=$(sed -n 's/^RungVault__ConnectionString=.*Password=\([^;]*\).*/\1/p' "$ENV_FILE" | head -1)
  fi
  [ -n "$pw" ] || pw=$(openssl rand -hex 20)
  local as_pg="runuser -u postgres --"
  $as_pg psql -tAc "SELECT 1 FROM pg_roles WHERE rolname='rungvault'" | grep -q 1 \
    || $as_pg psql -c "CREATE ROLE rungvault LOGIN PASSWORD '$pw'"
  $as_pg psql -c "ALTER ROLE rungvault PASSWORD '$pw'" >/dev/null
  $as_pg psql -tAc "SELECT 1 FROM pg_database WHERE datname='rungvault'" | grep -q 1 \
    || $as_pg createdb -O rungvault rungvault
  PG_CONN="Host=127.0.0.1;Database=rungvault;Username=rungvault;Password=$pw"
}

# ---- docker mode ------------------------------------------------------------------------------------------------
COMPOSE=()  # filled by compose_args
compose_args() {
  local d=${DOCKER_DIR:-$SRC_DIR}
  COMPOSE=(docker compose --project-directory "$d" -f "$d/docker-compose.yml")
  if [ -n "$HTTPS_HOST" ]; then COMPOSE+=(-f "$d/docker-compose.https.yml"); fi
}

docker_ok() { command -v docker >/dev/null 2>&1 && docker compose version >/dev/null 2>&1; }

ensure_docker() {
  step step_docker
  if docker_ok; then say "$(t docker_have)"; return; fi
  if ! command -v curl >/dev/null 2>&1; then
    if command -v apt-get >/dev/null 2>&1; then
      run apt-get update -qq
      apt_install ca-certificates curl
    elif [ "$DRY" = 0 ]; then
      die "$(t need_curl)"
    fi
  fi
  if [ "$DRY" = 1 ]; then run "install Docker with the official script from https://get.docker.com"; return; fi
  WORK=$(mktemp -d)
  curl -fsSL https://get.docker.com -o "$WORK/get-docker.sh"
  sh "$WORK/get-docker.sh"
  if have_systemd; then systemctl enable --now docker >/dev/null 2>&1 || true; fi
  docker_ok || die "$(t docker_fail)"
}

# Without the source, the Compose files are written here (same services as the ones in the repository, with a published image).
write_image_files() {
  if [ "$DRY" = 1 ]; then run "write the Compose files in $DOCKER_DIR"; return; fi
  install -d -m 0755 "$DOCKER_DIR"
  cat > "$DOCKER_DIR/docker-compose.yml" <<'EOF'
services:
  db:
    image: postgres:17
    restart: unless-stopped
    environment:
      POSTGRES_DB: rungvault
      POSTGRES_USER: rungvault
      POSTGRES_PASSWORD: ${DB_PASSWORD:?set DB_PASSWORD in .env}
    volumes: [pgdata:/var/lib/postgresql/data]
  app:
    image: ${RV_IMAGE:-ghcr.io/installation-04/rungvault}:${RV_VERSION:-latest}
    restart: unless-stopped
    depends_on: [db]
    ports: ["${RV_BIND:-0.0.0.0}:${RV_PORT:-8741}:8080"]
    environment:
      RungVault__Provider: postgres
      RungVault__ConnectionString: "Host=db;Database=rungvault;Username=rungvault;Password=${DB_PASSWORD}"
    volumes: [blobs:/data/blobs]
volumes:
  pgdata:
  blobs:
EOF
  cat > "$DOCKER_DIR/docker-compose.https.yml" <<'EOF'
services:
  app:
    ports: !reset []
    environment:
      ASPNETCORE_FORWARDEDHEADERS_ENABLED: "true"
  proxy:
    image: caddy:2
    restart: unless-stopped
    depends_on: [app]
    ports: ["80:80", "443:443"]
    environment:
      RUNGVAULT_HOST: ${RUNGVAULT_HOST:?set RUNGVAULT_HOST in .env}
    volumes:
      - ./Caddyfile:/etc/caddy/Caddyfile:ro
      - caddy_data:/data
volumes:
  caddy_data:
EOF
  cat > "$DOCKER_DIR/Caddyfile" <<'EOF'
{$RUNGVAULT_HOST} {
	encode zstd gzip
	header Strict-Transport-Security "max-age=31536000"
	reverse_proxy app:8080
}
EOF
}

# The Compose file reads these from .env next to it; the database password is generated once and kept.
docker_write_env() {
  local envf=$DOCKER_DIR/.env pw=""
  if [ -f "$envf" ]; then pw=$(sed -n 's/^DB_PASSWORD=//p' "$envf" | head -1); fi
  if [ -z "$pw" ]; then pw=$(head -c 24 /dev/urandom | od -An -tx1 | tr -d ' \n'); fi
  if [ "$IMAGE_MODE" = 1 ]; then write_image_files; fi
  if [ "$DRY" = 1 ]; then run "write $envf (DB_PASSWORD, RV_PORT=$PORT, RV_BIND=$BIND)"; return; fi
  (
    umask 077
    {
      echo "DB_PASSWORD=$pw"
      echo "RV_PORT=$PORT"
      echo "RV_BIND=$BIND"
      [ -n "$HTTPS_HOST" ] && echo "RUNGVAULT_HOST=$HTTPS_HOST"
      [ "$IMAGE_MODE" = 1 ] && { echo "RV_IMAGE=$IMAGE"; echo "RV_VERSION=$IMG_VERSION"; }
      true
    } > "$envf"
  )
  install -d -m 0755 "$CONF_DIR"
  cat > "$CONF_FILE" <<EOF
MODE='docker'
INSTALL_DIR='$DOCKER_DIR'
DOCKER_DIR='$DOCKER_DIR'
IMAGE_MODE='$IMAGE_MODE'
PORT='$PORT'
BIND='$BIND'
HTTPS_HOST='$HTTPS_HOST'
EOF
  chmod 0644 "$CONF_FILE"
}

docker_up() {
  step step_compose
  compose_args
  if [ "$IMAGE_MODE" = 1 ]; then
    run "${COMPOSE[@]}" pull
    run "${COMPOSE[@]}" up -d
  else
    run "${COMPOSE[@]}" up -d --build
  fi
  [ "$DRY" = 1 ] && return
  if [ -n "$HTTPS_HOST" ]; then
    say "$(t done_)"; tf open "https://$HTTPS_HOST"; return
  fi
  local host=$BIND
  [ "$host" = 0.0.0.0 ] && host=127.0.0.1
  for _ in $(seq 1 60); do
    if curl -fsS "http://$host:$PORT/api/health" >/dev/null 2>&1; then
      say "$(t done_)"
      tf open "http://$host:$PORT"
      say "$(t https)"
      return
    fi
    sleep 2
  done
  die "$(t docker_health_fail)"
}

# ---- installation -----------------------------------------------------------------------------------------------
write_env() {
  local tmp
  tmp=$(mktemp)
  {
    echo "ASPNETCORE_URLS=http://$BIND:$PORT"
    echo "RungVault__DataDir=$DATA_DIR"
    if [ "$DB" = sqlite ]; then
      echo "RungVault__Provider=sqlite"
    else
      echo "RungVault__Provider=postgres"
      echo "RungVault__ConnectionString=$PG_CONN"
    fi
    [ "$PROXY" = yes ] && echo "ASPNETCORE_FORWARDEDHEADERS_ENABLED=true"
    echo "RungVault__Update__RequestFile=$DATA_DIR/update.request"
    true
  } > "$tmp"
  install -d -m 0750 -o root -g "$SVC_USER" "$CONF_DIR"
  install -m 0640 -o root -g "$SVC_USER" "$tmp" "$ENV_FILE"
  rm -f "$tmp"
  cat > "$CONF_FILE" <<EOF
INSTALL_DIR='$INSTALL_DIR'
DATA_DIR='$DATA_DIR'
DB='$DB'
BIND='$BIND'
PORT='$PORT'
PROXY='$PROXY'
EOF
  chmod 0644 "$CONF_FILE"
}

write_unit() {
  cat > "$UNIT" <<EOF
[Unit]
Description=RungVault server
After=network-online.target postgresql.service
Wants=network-online.target

[Service]
Type=simple
User=$SVC_USER
Group=$SVC_USER
WorkingDirectory=$INSTALL_DIR/app
EnvironmentFile=$ENV_FILE
ExecStart=$INSTALL_DIR/app/RungVault.Api
Restart=on-failure
RestartSec=5
NoNewPrivileges=true
PrivateTmp=true
ProtectSystem=strict
ProtectHome=true
ReadWritePaths=$DATA_DIR

[Install]
WantedBy=multi-user.target
EOF
}

install_files() {
  step step_install
  if [ "$DRY" = 1 ]; then run "install into $INSTALL_DIR, data in $DATA_DIR, unit $UNIT"; return; fi
  id "$SVC_USER" >/dev/null 2>&1 || useradd --system --home-dir "$DATA_DIR" --shell /usr/sbin/nologin "$SVC_USER"
  install -d -m 0755 "$INSTALL_DIR"
  install -d -m 0750 -o "$SVC_USER" -g "$SVC_USER" "$DATA_DIR"
  if have_systemd; then systemctl stop rungvault 2>/dev/null || true; fi
  rm -rf "$INSTALL_DIR/app.prev"
  [ -d "$INSTALL_DIR/app" ] && mv "$INSTALL_DIR/app" "$INSTALL_DIR/app.prev"
  cp -r "$WORK/publish" "$INSTALL_DIR/app"
  chmod 0755 "$INSTALL_DIR/app/RungVault.Api"
  # Write the configuration (it needs the service group to exist).
  write_env
  if have_systemd; then
    write_unit
    systemctl daemon-reload
    systemctl enable rungvault >/dev/null 2>&1
  else
    tf nosystemd "cd $INSTALL_DIR/app && set -a && . $ENV_FILE && set +a && ./RungVault.Api"
  fi
}

start_and_check() {
  [ "$NO_START" = 1 ] && return
  have_systemd || return 0
  step step_start
  [ "$DRY" = 1 ] && { run systemctl restart rungvault; return; }
  systemctl restart rungvault
  local host=$BIND
  [ "$host" = 0.0.0.0 ] && host=127.0.0.1
  for _ in $(seq 1 30); do
    if curl -fsS "http://$host:$PORT/api/health" >/dev/null 2>&1; then
      say "$(t done_)"
      tf open "http://$host:$PORT"
      [ "$PROXY" = no ] && say "$(t https)"
      return
    fi
    sleep 2
  done
  die "$(t health_fail)"
}

# Update from the web interface. The application (unprivileged, read-only program folder) only writes the wanted version into
# $DATA_DIR/update.request; this root-owned path unit notices the file and runs this script's "apply-request" action, which
# validates the version and upgrades from the published release. The application never runs anything itself.
install_update_service() {
  have_systemd || return 0
  [ "$DRY" = 1 ] && { run "install the update service (watches $DATA_DIR/update.request)"; return; }
  local dest=$INSTALL_DIR/install-linux.sh
  if [ -f "$WORK/install-linux.sh" ]; then install -m 0755 "$WORK/install-linux.sh" "$dest"
  elif [ -n "$SELF" ] && [ -f "$SELF" ] && ! [ "$SELF" -ef "$dest" ]; then install -m 0755 "$SELF" "$dest"; fi
  [ -f "$dest" ] || return 0
  cat > "$UPDATE_UNIT" <<UNITEOF
[Unit]
Description=RungVault update (started from the web interface)

[Service]
Type=oneshot
ExecStart=/bin/bash $dest apply-request
UNITEOF
  cat > "$UPDATE_PATH" <<UNITEOF
[Unit]
Description=Watches for an update request from RungVault

[Path]
PathExists=$DATA_DIR/update.request
Unit=rungvault-update.service

[Install]
WantedBy=multi-user.target
UNITEOF
  systemctl daemon-reload
  systemctl enable --now rungvault-update.path >/dev/null 2>&1 || true
  # An installation made before this feature does not have the setting yet.
  if [ -f "$ENV_FILE" ] && ! grep -q '^RungVault__Update__RequestFile=' "$ENV_FILE"; then
    echo "RungVault__Update__RequestFile=$DATA_DIR/update.request" >> "$ENV_FILE"
  fi
}

# Action run by the update service: upgrades to the version found in the request file (a plain x.y.z, nothing else).
do_apply_request() {
  load_conf
  [ -n "${DATA_DIR:-}" ] || die "no installation found ($CONF_FILE)"
  local req=$DATA_DIR/update.request v
  [ -f "$req" ] || exit 0
  v=$(head -c 40 "$req" | tr -d '[:space:]')
  rm -f "$req"
  printf '%s' "$v" | grep -Eq '^[0-9]+\.[0-9]+\.[0-9]+$' || die "refused update request"
  YES=1; IMG_VERSION=$v
  do_upgrade
}

do_install() {
  wizard
  if [ "$MODE" = docker ]; then
    ensure_docker
    docker_write_env
    docker_up
    return
  fi
  ensure_toolchain
  get_program
  [ "$DB" = local-postgres ] && setup_postgres
  install_files
  install_update_service
  start_and_check
}

do_upgrade() {
  load_conf
  [ -n "${INSTALL_DIR:-}" ] || die "no installation found ($CONF_FILE)"
  say "$(t title): upgrade"
  if [ "${MODE:-native}" = docker ]; then
    [ "${IMAGE_MODE:-0}" = 1 ] || say "$(t gitpull)"
    ensure_docker
    docker_up
    return
  fi
  require_apt
  ensure_toolchain
  get_program
  step step_install
  if [ "$DRY" = 0 ]; then
    if have_systemd; then systemctl stop rungvault 2>/dev/null || true; fi
    rm -rf "$INSTALL_DIR/app.prev"
    mv "$INSTALL_DIR/app" "$INSTALL_DIR/app.prev"
    cp -r "$WORK/publish" "$INSTALL_DIR/app"
    chmod 0755 "$INSTALL_DIR/app/RungVault.Api"
    install_update_service
  fi
  start_and_check
}

do_uninstall() {
  load_conf
  if [ "${MODE:-native}" = docker ]; then
    step step_stop
    compose_args
    run "${COMPOSE[@]}" down
    run rm -f "$CONF_FILE"
    if [ "$PURGE" = 1 ]; then
      local ans=""
      if [ "$YES" = 0 ]; then
        printf '%s: ' "$(tf purge_ask "$(t purge_vol)")"
        read -r ans
        [ "$ans" = "$(t purge_word)" ] || exit 0
      fi
      run "${COMPOSE[@]}" down -v
      run rm -f "${DOCKER_DIR:-$SRC_DIR}/.env"
    else
      tf removed "$(t purge_vol)"
    fi
    return
  fi
  step step_stop
  if have_systemd && [ "$DRY" = 0 ]; then
    systemctl disable --now rungvault 2>/dev/null || true
  fi
  if have_systemd && [ "$DRY" = 0 ]; then systemctl disable --now rungvault-update.path 2>/dev/null || true; fi
  run rm -f "$UNIT" "$UPDATE_UNIT" "$UPDATE_PATH" "${INSTALL_DIR:-/opt/rungvault}/install-linux.sh"
  have_systemd && run systemctl daemon-reload
  run rm -rf "${INSTALL_DIR:-/opt/rungvault}/app" "${INSTALL_DIR:-/opt/rungvault}/app.prev"
  run rm -f "$ENV_FILE" "$CONF_FILE"
  if [ "$PURGE" = 0 ]; then tf removed "${DATA_DIR:-/var/lib/rungvault}"; fi
  if [ "$PURGE" = 1 ]; then
    local ans=""
    if [ "$YES" = 0 ]; then
      printf '%s: ' "$(tf purge_ask "${DATA_DIR:-/var/lib/rungvault}")"
      read -r ans
      [ "$ans" = "$(t purge_word)" ] || exit 0
    fi
    run rm -rf "${DATA_DIR:-/var/lib/rungvault}"
    tf purged "${DATA_DIR:-/var/lib/rungvault}"
  fi
}

# ---- main -------------------------------------------------------------------------------------------------------
preflight

if [ -z "$ACTION" ]; then
  if [ -f "$CONF_FILE" ]; then
    tf found "$(sed -n "s/^INSTALL_DIR='\(.*\)'/\1/p" "$CONF_FILE")"
    if [ "$YES" = 1 ]; then ACTION=upgrade; else
      read -r -p "$(t q_action) [u]: " c
      case ${c:-u} in u|U) ACTION=upgrade;; r|R) ACTION=install;; d|D) ACTION=uninstall;; *) exit 0;; esac
    fi
  else
    ACTION=install
  fi
fi

case $ACTION in
  install) do_install;;
  upgrade) do_upgrade;;
  apply-request) do_apply_request;;
  uninstall) do_uninstall;;
esac
