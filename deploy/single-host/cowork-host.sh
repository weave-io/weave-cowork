#!/usr/bin/env bash
# Weave CoWork on one Linux machine (Ubuntu 24.04 tested): the server, a pool for team templates, and Dex for sign-in, as
# systemd user services of the user who runs this. Experimental: for trying CoWork out, not for keeping anything you can't lose.
#
#   deploy/single-host/cowork-host.sh install --url https://cowork.example.ts.net   # once; the address people open
#   deploy/single-host/cowork-host.sh person add alex@lumen.example "Alex Morgan"  # a sign-in for each person (prints a password)
#
#   Or sign people in through an OpenID Connect provider you already run, instead of Dex (then `person add` is the provider's job):
#   deploy/single-host/cowork-host.sh install --url https://cowork.example.ts.net --oidc-authority https://login.example.com \
#     --oidc-client-id cowork --oidc-client-secret …   # or COWORK_HOST_OIDC_AUTHORITY, _CLIENT_ID, _CLIENT_SECRET in the environment
#   `install --dex` goes back to Dex.
#
#   deploy/single-host/cowork-host.sh pool XXXX-XXXX                               # after Where agents run → Add a pool
#   deploy/single-host/cowork-host.sh copilot-login                                # optional: GitHub Copilot as the model provider (interactive)
#   LIVEKIT_URL=wss://… LIVEKIT_API_KEY=… LIVEKIT_API_SECRET=… deploy/single-host/cowork-host.sh voice   # optional: voice channels
#   deploy/single-host/cowork-host.sh auto-update on                             # follow main: update when its checks pass (off: auto-update off)
#   deploy/single-host/cowork-host.sh status | logs [server|dex|pool|update] | stop | start | uninstall
#
# What it sets up:
# - Dex (an OpenID Connect provider) with one sign-in per person you add; it listens on 127.0.0.1:5556 under <url>/dex.
#   Not with --oidc-authority: then the server signs people in through that provider and nothing serves <url>/dex.
# - The CoWork server on 127.0.0.1:5880, data in ~/.local/share/cowork-host/data, signing people in through Dex.
# - A pool (rootless podman) that starts a sandbox per thread from cowork-sandbox-opencode:2.4.1, built here, under gVisor: runsc
#   is installed for this user into ~/.local/bin (deploy/sandbox/fetch-gvisor.sh, a pinned release checked against its SHA-512).
# Nothing listens on a public interface. Put HTTPS in front that serves <url>/ from 127.0.0.1:5880 and <url>/dex from
# 127.0.0.1:5556/dex and sets X-Forwarded-Proto: for example `cowork-host.sh tailscale-serve` on a Tailscale node, or Caddy.
set -euo pipefail

REPO="${COWORK_HOST_REPO:-$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)}"
CONF="$HOME/.config/cowork-host"
DATA="$HOME/.local/share/cowork-host"
UNITS="$HOME/.config/systemd/user"
DEX_IMAGE="ghcr.io/dexidp/dex:v2.44.0"
export XDG_RUNTIME_DIR="${XDG_RUNTIME_DIR:-/run/user/$(id -u)}"
export DOTNET_ROOT="$HOME/.dotnet" DOTNET_CLI_TELEMETRY_OPTOUT=1
export PATH="$HOME/.dotnet:$HOME/.bun/bin:$HOME/.local/bin:$PATH"

say() { printf '\n== %s\n' "$*"; }
die() { echo "$*" >&2; exit 1; }
need_conf() { [ -f "$CONF/host.env" ] || die "Not installed yet: run $0 install --url https://…"; . "$CONF/host.env"; }
uses_dex() { [ -z "${OIDC_AUTHORITY:-}" ]; }   # after need_conf: no provider of your own means Dex signs people in
dex_units() { uses_dex && echo cowork-dex; return 0; }

# The packages this host needs. install puts them in; every build (so every update) checks them first, so a host installed
# before a package was added here is told what to install instead of failing halfway through a build.
# bzip2: gVisor's release is a .tar.bz2 (deploy/sandbox/fetch-gvisor.sh).
HOST_PACKAGES=(podman uidmap passt slirp4netns git curl ca-certificates python3-bcrypt unzip bzip2)
missing_packages() {   # the ones of HOST_PACKAGES that aren't installed, space-separated
  local p missing=()
  for p in "${HOST_PACKAGES[@]}"; do
    case "$(dpkg-query -W -f='${Status}' "$p" 2>/dev/null)" in *" installed") ;; *) missing+=("$p");; esac
  done
  echo "${missing[*]}"
}
need_packages() {
  local missing; missing="$(missing_packages)"
  [ -z "$missing" ] || die "This host is missing packages CoWork now needs: $missing. Install them with: sudo apt-get install -y $missing"
}

dex_config() {   # writes Dex's config from host.env and the people file
  need_conf
  {
    echo "issuer: ${COWORK_URL}/dex"
    echo "storage: { type: memory }"
    echo "web: { http: 127.0.0.1:5556 }"
    echo "oauth2: { skipApprovalScreen: true }"
    echo "enablePasswordDB: true"
    echo "staticClients:"
    echo "  - { id: cowork, name: Weave CoWork, secret: '${CLIENT_SECRET}', redirectURIs: ['${COWORK_URL}/signin-oidc'] }"
    echo "staticPasswords:"
    if [ -s "$CONF/people.tsv" ]; then
      while IFS=$'\t' read -r email name id hash; do
        echo "  - { email: '${email}', username: '${name//\'/}', userID: '${id}', hash: '${hash}' }"
      done < "$CONF/people.tsv"
    else
      echo "  []"
    fi
  } > "$CONF/dex.yaml"
  chmod 600 "$CONF/dex.yaml"
}

write_units() {
  mkdir -p "$UNITS"
  if ! uses_dex; then
    systemctl --user disable --now cowork-dex.service >/dev/null 2>&1 || true
    rm -f "$UNITS/cowork-dex.service"
  else
  cat > "$UNITS/cowork-dex.service" <<EOF
[Unit]
Description=Weave CoWork sign-in (Dex)
[Service]
ExecStartPre=-/usr/bin/podman rm -f cowork-dex
ExecStart=/usr/bin/podman run --rm --name cowork-dex --label cowork.host=dex --network host --user 0:0 -v %h/.config/cowork-host/dex.yaml:/etc/dex/config.yaml:ro ${DEX_IMAGE} dex serve /etc/dex/config.yaml
ExecStop=/usr/bin/podman stop -t 5 cowork-dex
Restart=on-failure
[Install]
WantedBy=default.target
EOF
  fi
  cat > "$UNITS/cowork-server.service" <<EOF
[Unit]
Description=Weave CoWork server
After=cowork-dex.service
[Service]
EnvironmentFile=%h/.config/cowork-host/server.env
WorkingDirectory=%h/.local/share/cowork-host/app
ExecStart=%h/.dotnet/dotnet %h/.local/share/cowork-host/app/CoWork.Server.dll
Restart=on-failure
MemoryMax=4G
[Install]
WantedBy=default.target
EOF
  cat > "$UNITS/cowork-pool.service" <<EOF
[Unit]
Description=Weave CoWork pool
After=cowork-server.service
[Service]
Environment=COWORK_RUNNER_CONFIG=%h/.config/cowork-host/runner
ExecStart=%h/.local/share/cowork-host/runner/cowork-runner pool run
Restart=on-failure
MemoryMax=1G
[Install]
WantedBy=default.target
EOF
  systemctl --user daemon-reload
}

# Each build step says "== [n/4] …" as it starts; an update reports each to the server as the build reaches it (follow_build).
BUILD_STEPS=4
build_says() { say "[$1/$BUILD_STEPS] $2"; }   # build_says <n> <what the step does>

build() {
  need_packages
  build_says 1 "Building the web app from $REPO"
  (cd "$REPO/web" && bun install --frozen-lockfile >/dev/null && bun run build >/dev/null)
  build_says 2 "Building the server and the runner"
  rm -rf "$DATA/app.new" "$DATA/runner.new"
  # linux-x64 only: ONNX Runtime's libraries for other systems stay out (the server fetches its embedding model into the data folder once)
  dotnet publish "$REPO/src/CoWork.Server/CoWork.Server.csproj" -c Release -r linux-x64 --self-contained false -o "$DATA/app.new" --nologo -v quiet
  dotnet publish "$REPO/src/CoWork.Runner/CoWork.Runner.csproj" -c Release -r linux-x64 --self-contained true \
    -p:PublishSingleFile=true -o "$DATA/runner.new" --nologo -v quiet
  git -C "$REPO" rev-parse HEAD > "$DATA/app.new/.cowork-commit" 2>/dev/null || true   # which commit this build is
  build_says 3 "Building the sandbox image (OpenCode 2.4.1 from npm, checked)"
  "$REPO/deploy/sandbox/build.sh"
  "$REPO/deploy/sandbox/fetch-opencode.sh" "$HOME/.local/bin/opencode"   # the host's own copy, for copilot-login
  build_says 4 "Installing gVisor (runsc), which the pool runs sandboxes under"
  "$REPO/deploy/sandbox/fetch-gvisor.sh" "$HOME/.local/bin"
  # Only a build that got this far takes the running one's place: one that failed above leaves it where it runs from.
  rm -rf "$DATA/app.prev" "$DATA/runner.prev"   # the build before this one stays, for auto-update to go back to
  [ ! -d "$DATA/app" ] || mv "$DATA/app" "$DATA/app.prev"
  [ ! -d "$DATA/runner" ] || mv "$DATA/runner" "$DATA/runner.prev"
  mv "$DATA/app.new" "$DATA/app"; mv "$DATA/runner.new" "$DATA/runner"
}

# Writes host.env and server.env from install's options, keeping what an earlier install chose unless an option changes it.
configure() {
  local url="" dex=""
  local authority="${COWORK_HOST_OIDC_AUTHORITY:-}" client_id="${COWORK_HOST_OIDC_CLIENT_ID:-}" client_secret="${COWORK_HOST_OIDC_CLIENT_SECRET:-}"
  while [ $# -gt 0 ]; do
    case "$1" in
      --url) url="${2%/}"; shift 2;;
      --oidc-authority) authority="${2%/}"; shift 2;;
      --oidc-client-id) client_id="$2"; shift 2;;
      --oidc-client-secret) client_secret="$2"; shift 2;;
      --dex) dex=1; shift;;
      *) die "Unknown option $1";;
    esac
  done
  [ -n "$url" ] || [ -f "$CONF/host.env" ] || die "Give the address people will open: $0 install --url https://…"
  [ -z "$dex" ] || [ -z "$authority" ] || die "Choose one: --dex, or --oidc-authority for a provider of your own."
  if [ -n "$authority" ]; then
    [ -n "$client_id" ] || die "Give the client id CoWork has at $authority: --oidc-client-id …"
    case "$authority" in https://*) ;; *) die "The OIDC authority must be an https:// address: $authority";; esac
  fi
  case "$authority$client_id$client_secret" in *[[:space:]\"\'\\]*) die "OIDC settings can't contain spaces, quotes or backslashes.";; esac
  mkdir -p "$CONF" "$DATA/data" "$CONF/runner"; chmod 700 "$CONF"

  local COWORK_URL="" CLIENT_SECRET="" OIDC_AUTHORITY="" OIDC_CLIENT_ID="" OIDC_CLIENT_SECRET=""
  [ ! -f "$CONF/host.env" ] || . "$CONF/host.env"
  [ -z "$url" ] || COWORK_URL="$url"
  [ -n "$CLIENT_SECRET" ] || CLIENT_SECRET="$(head -c 24 /dev/urandom | base64 | tr -dc 'A-Za-z0-9')"   # Dex's client secret
  if [ -n "$dex" ]; then OIDC_AUTHORITY="" OIDC_CLIENT_ID="" OIDC_CLIENT_SECRET=""
  elif [ -n "$authority" ]; then OIDC_AUTHORITY="$authority" OIDC_CLIENT_ID="$client_id" OIDC_CLIENT_SECRET="$client_secret"
  fi
  (umask 077; printf 'COWORK_URL=%s\nCLIENT_SECRET=%s\nOIDC_AUTHORITY=%s\nOIDC_CLIENT_ID=%s\nOIDC_CLIENT_SECRET=%s\n' \
    "$COWORK_URL" "$CLIENT_SECRET" "$OIDC_AUTHORITY" "$OIDC_CLIENT_ID" "$OIDC_CLIENT_SECRET" > "$CONF/host.env")

  local voice=""; voice="$(grep -E '^(LIVEKIT_|COWORK_COPILOT_AUTH=)' "$CONF/server.env" 2>/dev/null || true)"   # kept across installs
  {
    echo "COWORK_DATA=$DATA/data"
    echo "ASPNETCORE_URLS=http://127.0.0.1:5880"
    if [ -n "$OIDC_AUTHORITY" ]; then
      echo "COWORK_OIDC__AUTHORITY=$OIDC_AUTHORITY"
      echo "COWORK_OIDC__CLIENTID=$OIDC_CLIENT_ID"
      echo "COWORK_OIDC__CLIENTSECRET=$OIDC_CLIENT_SECRET"
    else
      echo "COWORK_OIDC__AUTHORITY=$COWORK_URL/dex"
      echo "COWORK_OIDC__CLIENTID=cowork"
      echo "COWORK_OIDC__CLIENTSECRET=$CLIENT_SECRET"
    fi
    echo "DOTNET_ROOT=$HOME/.dotnet"
    [ -z "$voice" ] || echo "$voice"
  } > "$CONF/server.env.new"
  chmod 600 "$CONF/server.env.new"; mv "$CONF/server.env.new" "$CONF/server.env"
  touch "$CONF/people.tsv"; chmod 600 "$CONF/people.tsv"
}

cmd_install() {
  configure "$@"
  need_conf

  say "Packages (sudo): ${HOST_PACKAGES[*]}; and lingering, so the services run without a login"
  sudo apt-get update -qq
  sudo DEBIAN_FRONTEND=noninteractive apt-get install -y -qq "${HOST_PACKAGES[@]}" >/dev/null
  sudo loginctl enable-linger "$USER"

  if ! dotnet --list-sdks 2>/dev/null | grep -q '^10\.'; then
    say ".NET 10 SDK into ~/.dotnet"
    curl -fsSL https://dot.net/v1/dotnet-install.sh -o "$DATA/dotnet-install.sh"
    bash "$DATA/dotnet-install.sh" --channel 10.0 --install-dir "$HOME/.dotnet" >/dev/null
  fi
  if ! command -v bun >/dev/null; then
    say "bun into ~/.bun"
    curl -fsSL https://bun.sh/install | bash >/dev/null
  fi

  build
  if uses_dex; then podman pull -q "$DEX_IMAGE" >/dev/null; dex_config; fi
  write_units
  systemctl --user enable --now $(dex_units) cowork-server.service >/dev/null
  for _ in $(seq 60); do curl -fs -o /dev/null http://127.0.0.1:5880/api/setup/status && break; sleep 1; done
  curl -fs -o /dev/null http://127.0.0.1:5880/api/setup/status || die "The server didn't start: $0 logs server"

  say "Installed. Next:"
  if uses_dex; then
  cat <<EOF
  1. HTTPS in front, serving $COWORK_URL/ from 127.0.0.1:5880 and $COWORK_URL/dex from 127.0.0.1:5556/dex
     (on a Tailscale node: $0 tailscale-serve).
  2. A sign-in for yourself: $0 person add you@example.com "Your Name"
  3. Open $COWORK_URL and set the server up: the first person to arrive is its admin. Invite the others with links,
     and add each of them here too ($0 person add …).
EOF
  else
  cat <<EOF
  1. HTTPS in front, serving $COWORK_URL/ from 127.0.0.1:5880 (on a Tailscale node: $0 tailscale-serve).
  2. At $OIDC_AUTHORITY, the client $OIDC_CLIENT_ID allows the redirect $COWORK_URL/signin-oidc and the scopes openid, profile
     and email, and each person who will use CoWork has an account there.
  3. Open $COWORK_URL and set the server up: the first person to arrive is its admin. Invite the others with links.
EOF
  fi
  cat <<EOF
  4. For team templates: server menu → Where agents run → Add a pool, then $0 pool XXXX-XXXX
  5. For the agents' models: $0 copilot-login (GitHub Copilot signed in here), or Server settings → Models with an API key.
EOF
}

cmd_person() {
  [ "${1:-}" = "add" ] || die "Usage: $0 person add <email> [\"Display name\"]"
  local email="${2:?email}" name="${3:-${2%@*}}"
  need_conf
  uses_dex || die "People sign in through $OIDC_AUTHORITY: give them an account there, then an invite link from CoWork."
  grep -q "^${email}"$'\t' "$CONF/people.tsv" 2>/dev/null && die "$email can already sign in."
  local pw hash id
  pw="$(head -c 18 /dev/urandom | base64 | tr -dc 'A-Za-z0-9' | head -c 16)"
  hash="$(PW="$pw" python3 -c 'import bcrypt,os; print(bcrypt.hashpw(os.environ["PW"].encode(), bcrypt.gensalt(10)).decode())')"
  id="$(cat /proc/sys/kernel/random/uuid)"
  printf '%s\t%s\t%s\t%s\n' "$email" "$name" "$id" "$hash" >> "$CONF/people.tsv"
  dex_config
  systemctl --user restart cowork-dex.service
  echo "$email can sign in at $COWORK_URL with the password: $pw"
  echo "(Shown once. They still need an invite link from CoWork, except the first person, who sets the server up.)"
}

cmd_pool() {
  local code="${1:?Usage: $0 pool XXXX-XXXX [slots] [memory]}" slots="${2:-4}" memory="${3:-1500M}"
  need_conf
  COWORK_RUNNER_CONFIG="$CONF/runner" "$DATA/runner/cowork-runner" pool connect http://127.0.0.1:5880 --code "$code" \
    --slots "$slots" --memory "$memory" --host "$(hostname -s)" --enrol-only
  systemctl --user enable --now cowork-pool.service >/dev/null
  echo "The pool is running. It shows under Where agents run."
}

cmd_copilot_login() {
  echo "Sign this machine's OpenCode in to GitHub Copilot. CoWork's gateway then forwards every sandbox's model calls to"
  echo "that Copilot account (Server settings → Models → GitHub Copilot). Use a server only you, or a short demo, relies on."
  echo "Run this in an interactive terminal: OpenCode asks for the GitHub deployment type (Enter for github.com), then shows a device code."
  opencode auth login github-copilot
  cmd_copilot_sync
}

# OpenCode 2 keeps its sign-ins in its own database, not in the auth.json CoWork's gateway reads: copy the GitHub token of the
# active Copilot sign-in from `opencode auth export` into a file of the gateway's shape, and point the server at it.
cmd_copilot_sync() {
  need_conf
  local out="$CONF/copilot-auth.json"
  (umask 077; opencode auth export | python3 -c '
import json, sys
entries = json.load(sys.stdin)
entries = entries if isinstance(entries, list) else [entries]
cop = [e for e in entries if isinstance(e, dict) and e.get("integrationID") == "github-copilot"]
cop.sort(key=lambda e: not e.get("active"))
v = (cop[0].get("value") or {}) if cop else {}
token = v.get("refresh") or v.get("access")
if not token:
    sys.exit("OpenCode has no GitHub Copilot sign-in: run copilot-login first.")
print(json.dumps({"github-copilot": {"type": "oauth", "refresh": token}}))' > "$out.new") || { rm -f "$out.new"; exit 1; }
  mv "$out.new" "$out"
  chmod 600 "$out"
  sed -i '/^COWORK_COPILOT_AUTH=/d' "$CONF/server.env"
  echo "COWORK_COPILOT_AUTH=$out" >> "$CONF/server.env"
  systemctl --user restart cowork-server.service
  echo "The server reads the Copilot sign-in from $out. Pick GitHub Copilot under Server settings → Models."
}

cmd_voice() {   # voice channels through a LiveKit server (LiveKit Cloud, or your own): the values come from the environment, not argv
  need_conf
  [ -n "${LIVEKIT_URL:-}" ] && [ -n "${LIVEKIT_API_KEY:-}" ] && [ -n "${LIVEKIT_API_SECRET:-}" ] \
    || die "Usage: LIVEKIT_URL=wss://… LIVEKIT_API_KEY=… LIVEKIT_API_SECRET=… $0 voice"
  case "$LIVEKIT_URL" in wss://*|ws://*) ;; *) die "LIVEKIT_URL is the address browsers use: wss://…";; esac
  sed -i '/^LIVEKIT_/d' "$CONF/server.env"
  printf 'LIVEKIT_URL=%s\nLIVEKIT_API_KEY=%s\nLIVEKIT_API_SECRET=%s\n' "$LIVEKIT_URL" "$LIVEKIT_API_KEY" "$LIVEKIT_API_SECRET" >> "$CONF/server.env"
  chmod 600 "$CONF/server.env"
  systemctl --user restart cowork-server.service
  for _ in $(seq 60); do curl -fs -o /dev/null http://127.0.0.1:5880/api/setup/status && break; sleep 1; done
  echo "Voice is on: voice channels use $LIVEKIT_URL. Browsers need the server's HTTPS address to use the microphone."
}

cmd_start() {
  need_conf
  systemctl --user start $(dex_units) cowork-server
  # The pool comes back if it was set up (`pool` enables it); try-restart would leave a pool that `stop` stopped down.
  if systemctl --user is-enabled -q cowork-pool 2>/dev/null; then systemctl --user start cowork-pool; fi
  if systemctl --user is-enabled -q cowork-update.timer 2>/dev/null; then systemctl --user start cowork-update.timer; fi
}

cmd_tailscale_serve() {
  need_conf
  command -v tailscale >/dev/null || die "Tailscale isn't installed on this machine."
  # tailscale serve waits forever when the tailnet has Serve or HTTPS certificates off: check first, and say what's missing
  local certs
  certs="$(tailscale status --json 2>/dev/null | python3 -c 'import json,sys; print(" ".join(json.load(sys.stdin).get("CertDomains") or []))' 2>/dev/null || true)"
  [ -n "$certs" ] || die "This tailnet has no HTTPS certificates, so tailscale serve can't give $COWORK_URL a certificate.
A tailnet admin turns on MagicDNS, HTTPS Certificates (admin console, DNS) and Serve, then run this again."
  case " $certs " in *" ${COWORK_URL#https://} "*) ;; *) echo "Note: $COWORK_URL isn't this machine's certificate name ($certs)." >&2;; esac
  timeout 60 sudo tailscale serve --bg --https=443 http://127.0.0.1:5880 \
    || die "tailscale serve didn't finish. If it asked for Serve to be turned on, a tailnet admin does that at the link it printed."
  if uses_dex; then
    timeout 60 sudo tailscale serve --bg --https=443 --set-path=/dex http://127.0.0.1:5556/dex || die "tailscale serve for /dex didn't finish."
  fi
  sudo tailscale serve status
}

# ---- Updates from main: `auto-update` once, or every 5 minutes with `auto-update on` ----
# When origin/main has moved and GitHub says that commit passed the checks main requires, it builds that commit while the server
# keeps running, then stops the server, backs up the database (the last 10 copies stay) and starts the new build. If the build
# fails, the running server and its database are left alone; if the new server isn't healthy within a minute, it goes back to
# the build and the database it had. Each step is a line in the journal (cowork-update) and in updates.log.
UPDATE_CHECKS=(".NET build and test" "Web type check, test and build")

update_log() { local line; line="$(date -u +%FT%TZ) $*"; echo "$line"; echo "$line" >> "$DATA/updates.log"; }
built_commit() { cat "$DATA/app/.cowork-commit" 2>/dev/null || true; }

github_repo() {   # owner/name of origin on GitHub
  local u; u="$(git -C "$REPO" remote get-url origin)"; u="${u%.git}"
  u="${u#git@github.com:}"; u="${u#ssh://git@github.com/}"; u="${u#https://github.com/}"; echo "$u"
}

check_runs() {   # GitHub's check runs for a commit: through gh when it's signed in, else the public API (no token)
  local path="repos/$(github_repo)/commits/$1/check-runs?per_page=100"
  if command -v gh >/dev/null && gh auth status >/dev/null 2>&1; then gh api "$path"
  else curl -fsSL -H 'Accept: application/vnd.github+json' "https://api.github.com/$path"; fi
}

ci_state() {   # check runs (JSON) on stdin → green, pending, failed, cancelled, or none (no runs of the checks at all)
  python3 -c '
import json, sys
runs = json.load(sys.stdin).get("check_runs") or []
states = []
for name in sys.argv[1:]:
    mine = sorted((r for r in runs if r.get("name") == name), key=lambda r: r.get("started_at") or "")
    if not mine: states.append("none")
    elif mine[-1].get("status") != "completed": states.append("pending")
    elif mine[-1].get("conclusion") in ("success", "skipped", "neutral"): states.append("green")
    elif mine[-1].get("conclusion") == "cancelled": states.append("cancelled")   # a newer push to main cancelled it
    else: states.append("failed")
s = set(states)
print("failed" if "failed" in s else "pending" if "pending" in s or s == {"none", "green"} else "none" if s == {"none"}
      else "cancelled" if "cancelled" in s else "green")' "${UPDATE_CHECKS[@]}"
}

backup_db() {   # an online copy of the database as backups/<name>.db; only the newest 10 stay
  mkdir -p "$DATA/backups"
  python3 -c '
import sqlite3, sys
src, dst = sqlite3.connect(sys.argv[1]), sqlite3.connect(sys.argv[2])
src.backup(dst); dst.close(); src.close()' "$DATA/data/cowork.db" "$DATA/backups/$1.db" || return 1   # also where set -e is off
  ls -1 "$DATA/backups"/*.db | sort -r | tail -n +11 | xargs -r rm -f
}

# ---- Telling the server what the updater did (Hosting: POST /api/hosting/updates, docs/architecture/event-model/version-and-updates.html) ----
# The server writes the updater's token to its data folder ($DATA/data/updater.token, readable only by this user) and shows admins what the
# updater tells it under Updates. A report that can't be sent (the server is stopped, or older than the route) is only logged: it never
# fails or holds up an update.
REPORT_URL="${COWORK_HOST_REPORT_URL:-http://127.0.0.1:5880/api/hosting/updates}"   # another only for checks

json() {   # json key=text key:=raw … → one JSON object; key= (empty) is null
  python3 -c '
import json, sys
o = {}
for a in sys.argv[1:]:
    k, v = a.split("=", 1)
    if k.endswith(":"): o[k[:-1]] = json.loads(v)
    else: o[k] = v if v != "" else None
print(json.dumps(o))' "$@"
}

report() {   # report key=text key:=raw …: one report to the server; never fails
  local token body
  token="$(cat "$DATA/data/updater.token" 2>/dev/null)" || return 0
  [ -n "$token" ] || return 0
  body="$(json "$@" 2>/dev/null)" || return 0
  curl -fsS -m 10 -o /dev/null -H @<(printf 'Authorization: Bearer %s\n' "$token") -H 'Content-Type: application/json' \
    --data-binary @- "$REPORT_URL" <<<"$body" 2>/dev/null || echo "Couldn't tell the server ($1); the update goes on regardless." >&2
  return 0
}

host_script() { local r="$REPO"; [ "${r#"$HOME"/}" = "$r" ] || r="~/${r#"$HOME"/}"; echo "$r/deploy/single-host/cowork-host.sh"; }

report_setup() {   # report_setup true|false: this updater, and whether it updates by itself
  report report=setup updater="The single-host script" machine="$(hostname -s 2>/dev/null || true)" follows=main everyMinutes:=5 automatic:="$1" \
    turnOnCommand="$(host_script) auto-update on" logsCommand="$(host_script) logs update"
}

report_main() {   # report_main <running commit>: how many commits main is ahead of it, how many of those passed their checks, the newest that did
  local newest_main behind c passed=0 newest=""
  newest_main="$(git -C "$REPO" rev-parse origin/main 2>/dev/null)" || return 0
  behind="$(git -C "$REPO" rev-list --count --first-parent "$1..origin/main" 2>/dev/null)" || return 0
  for c in $(git -C "$REPO" rev-list --first-parent --max-count="$UPDATE_LOOKBACK" "$1..origin/main" 2>/dev/null); do
    [ "$(commit_state "$c" "$newest_main" 2>/dev/null)" = green ] || continue
    passed=$((passed + 1)); [ -n "$newest" ] || newest="$c"
  done
  report report=main behind:="$behind" passed:="$passed" newest="$newest"
}

report_failed() {   # report_failed <from> <to> <step> <output> <went back: true|false> <healthy: true|false>
  report report=failed from="$1" to="$2" step="$3" output="$4" wentBack:="$5" healthy:="$6"
}

step_name() {   # step_name <a build's "== …" line> → the step, as Updates shows it: "Building the sandbox image"
  sed -e 's/^== //' -e 's/^\[[0-9]*\/[0-9]*\] //' -e 's/ (.*//' -e 's/ from \/.*//' <<<"$1"
}

build_step() {   # the build step a build's output got to, from its "== …" lines: "Building the sandbox image"
  local line; line="$(grep '^== ' "$1" 2>/dev/null | tail -1)" || true
  if [ -n "$line" ]; then step_name "$line"; else echo "Building the new version"; fi
}

build_steps() {   # build_steps <build output> → how many steps that build has (its "== [n/N]" lines say), or nothing
  grep -o '^== \[[0-9]*/[0-9]*\]' "$1" 2>/dev/null | tail -1 | sed 's/.*\///; s/\]//' || true
}

report_step() {   # report_step <from> <to> <step> [<number> <of>]: the update reached that step
  if [ -n "${4:-}" ]; then report report=step from="$1" to="$2" step="$3" number:="$4" of:="$5"
  else report report=step from="$1" to="$2" step="$3"; fi
}

# Copies a build's output (on stdin) to stdout and to <log>, and reports each step to the server as the build reaches it: "== [2/4] …" is
# step 2 of 5, the switch to the new version being the last. Never fails, so the build's own exit status is the pipeline's.
follow_build() {   # follow_build <from> <to> <log>
  local line n of
  : > "$3"
  while IFS= read -r line || [ -n "$line" ]; do
    printf '%s\n' "$line"; printf '%s\n' "$line" >> "$3"
    if [[ $line =~ ^==\ \[([0-9]+)/([0-9]+)\]\  ]]; then
      n="${BASH_REMATCH[1]}"; of="${BASH_REMATCH[2]}"
      report_step "$1" "$2" "$(step_name "$line")" "$n" "$((of + 1))"
    fi
  done
  return 0
}

# Main often moves on before its checks finish, and CI checks only the last commit of each push (a rebase merge pushes
# several), so the target is the newest of main's recent commits, newer than the one running, whose checks passed.
# Final answers are remembered, so each run asks GitHub only about commits still being checked.
UPDATE_LOOKBACK=20

commit_state() {   # commit_state <commit> <main's newest commit> → green, pending, failed, cancelled or unchecked
  local s; s="$(awk -v c="$1" '$1 == c { print $2 }' "$DATA/checks.cache" 2>/dev/null | tail -1)"
  if [ -z "$s" ]; then
    s="$(check_runs "$1" | ci_state)" || return 1
    if [ "$s" = none ]; then
      if [ "$1" = "$2" ]; then s=pending; else s=unchecked; fi   # the newest may not have started; the others never will
    fi
    if [ "$s" != pending ]; then
      echo "$1 $s" >> "$DATA/checks.cache"; tail -n 200 "$DATA/checks.cache" > "$DATA/checks.cache.new"; mv "$DATA/checks.cache.new" "$DATA/checks.cache"
      [ "$s" != failed ] || update_log "main at ${1:0:7} failed its checks; not updating to it" >&2
    fi
  fi
  echo "$s"
}

pick_target() {   # pick_target <running commit> → prints the commit to update to, or nothing
  local c newest; newest="$(git -C "$REPO" rev-parse origin/main)"
  for c in $(git -C "$REPO" rev-list --first-parent --max-count="$UPDATE_LOOKBACK" origin/main); do
    [ "$c" != "$1" ] || return 0
    [ "$(cat "$DATA/update-failed" 2>/dev/null)" != "$c" ] || continue   # tried, and went back: not again
    case "$(commit_state "$c" "$newest")" in green) echo "$c"; return 0;; "") return 0;; esac
  done
}

# Builds with that commit's own build steps (its copy of this script, in a process of its own so set -e holds), so a step or
# a package check added in that commit applies to the update that brings it, not only to the one after.
build_commit() { git -C "$REPO" checkout -q --detach "$1" && bash "$REPO/deploy/single-host/cowork-host.sh" build; }
restart_server() { systemctl --user restart cowork-server.service; systemctl --user try-restart cowork-pool.service 2>/dev/null || true; }
server_healthy() {
  for _ in $(seq 60); do curl -fs -o /dev/null http://127.0.0.1:5880/api/setup/status && return 0; sleep 1; done
  return 1
}

put_back_build() {   # put_back_build <commit>: that commit's build, if a build of another one took its place
  if [ "$(built_commit)" != "$1" ] && [ -d "$DATA/app.prev" ]; then
    rm -rf "$DATA/app" "$DATA/runner"; mv "$DATA/app.prev" "$DATA/app"; mv "$DATA/runner.prev" "$DATA/runner"
  fi
  git -C "$REPO" checkout -q --detach "$1" || true
}

roll_back() {   # roll_back <commit> <backup>: that commit's build and the database as it was when the server stopped for the switch
  local to="$1" backup="$2"
  systemctl --user stop cowork-server.service || true
  put_back_build "$to"
  rm -f "$DATA/data/cowork.db-wal" "$DATA/data/cowork.db-shm"
  cp "$DATA/backups/$backup.db" "$DATA/data/cowork.db"
  restart_server || true
}

# The running server keeps taking posts while the new commit builds (minutes), so nothing touches it or its database until
# the build has finished: a build that fails leaves both alone. The backup is taken with the server stopped, right before the
# switch, so going back to it loses nothing the old server wrote.
update_to() {   # update_to <from> <to>
  local from="$1" to="$2" backup built=0 started=$SECONDS output healthy=false steps
  backup="$(date -u +%Y%m%dT%H%M%SZ)-${from:0:7}"
  update_log "Updating from ${from:0:7} to ${to:0:7}"
  report report=started from="$from" to="$to" step="Building the new version"
  build_commit "$to" 2>&1 | follow_build "$from" "$to" "$DATA/update-build.log" || built=$?
  if [ "$built" -ne 0 ]; then
    put_back_build "$from"
    echo "$to" > "$DATA/update-failed"   # not tried again: the next commit on main is
    update_log "${to:0:7} didn't build; still on ${from:0:7}, which kept running: see $0 logs update"
    report_failed "$from" "$to" "$(build_step "$DATA/update-build.log")" "$(tail -n 40 "$DATA/update-build.log")" false true
    return 1
  fi
  # The last step the server hears of: once it stops for the switch it can't take reports, and the next it hears is updated or failed.
  steps="$(build_steps "$DATA/update-build.log")"
  report_step "$from" "$to" "Switching to the new version" ${steps:+"$((steps + 1))" "$((steps + 1))"}
  if ! { systemctl --user stop cowork-server.service && backup_db "$backup"; }; then
    put_back_build "$from"
    restart_server || true
    update_log "Couldn't back up the database, so not updating to ${to:0:7}; still on ${from:0:7}"
    if server_healthy; then healthy=true; fi
    report_failed "$from" "$to" "Backing up the database" "" true "$healthy"
    return 1
  fi
  if restart_server && server_healthy; then
    rm -f "$DATA/update-failed"
    update_log "Updated to ${to:0:7}"
    report report=updated from="$from" to="$to" took:="$((SECONDS - started))"
    report_main "$to"
    return 0
  fi
  output="$(journalctl --user --no-pager -o cat -n 40 -u cowork-server.service 2>/dev/null || true)"   # what the new build said as it failed to start
  roll_back "$from" "$backup"
  echo "$to" > "$DATA/update-failed"   # not tried again: the next commit on main is
  if server_healthy; then healthy=true; update_log "Update failed, still on ${from:0:7}: see $0 logs update"
  else update_log "Update failed, and ${from:0:7} isn't healthy either: see $0 logs server"; fi
  # Only now, after going back: the database it restored is from before the update, so a report sent earlier would be gone with it.
  report_failed "$from" "$to" "Starting the new version" "$output" true "$healthy"
  return 1
}

cmd_auto_update() {
  case "${1:-}" in
    on) update_timer_on; report_setup true; return;;
    off) systemctl --user disable --now cowork-update.timer 2>/dev/null || true; echo "Automatic updates are off."; report_setup false; return;;
    "") ;;
    *) die "Usage: $0 auto-update [on|off]";;
  esac
  need_conf
  # Updating checks out a new copy of this script: run from a copy of our own, so bash never reads a changed file.
  if [ -z "${COWORK_HOST_COPY:-}" ]; then
    cp "${BASH_SOURCE[0]}" "$DATA/cowork-host.running.sh"
    COWORK_HOST_COPY=1 COWORK_HOST_REPO="$REPO" exec bash "$DATA/cowork-host.running.sh" auto-update
  fi
  exec 9>"$DATA/update.lock"; flock -n 9 || { echo "An update is already running."; return 0; }
  local current target
  current="$(built_commit)"; [ -n "$current" ] || current="$(git -C "$REPO" rev-parse HEAD)"
  git -C "$REPO" fetch -q origin main || { update_log "Couldn't fetch main; still on ${current:0:7}"; return 1; }
  # the server hears how this updater is set up and what main has on every run; it records only what changed
  if systemctl --user is-enabled -q cowork-update.timer 2>/dev/null; then report_setup true; else report_setup false; fi
  report_main "$current"
  [ "$(git -C "$REPO" rev-parse origin/main)" != "$current" ] || { echo "Up to date at ${current:0:7}."; return 0; }
  target="$(pick_target "$current")"
  [ -n "$target" ] || { echo "Nothing on main newer than ${current:0:7} has passed its checks yet."; return 0; }
  update_to "$current" "$target"
}

update_timer_on() {
  need_conf
  mkdir -p "$UNITS"
  cat > "$UNITS/cowork-update.service" <<EOF
[Unit]
Description=Weave CoWork: update from main when its checks pass
[Service]
Type=oneshot
ExecStart=$REPO/deploy/single-host/cowork-host.sh auto-update
TimeoutStartSec=45min
MemoryMax=3500M
MemorySwapMax=0
EOF
  cat > "$UNITS/cowork-update.timer" <<EOF
[Unit]
Description=Weave CoWork: look for an update every 5 minutes
[Timer]
OnBootSec=3min
OnUnitInactiveSec=5min
[Install]
WantedBy=timers.target
EOF
  systemctl --user daemon-reload
  systemctl --user enable --now cowork-update.timer >/dev/null
  echo "Automatic updates are on: every 5 minutes. See $0 logs update, or $DATA/updates.log."
}

# Sourced (as its check does), the script only defines its functions.
[ "${BASH_SOURCE[0]}" = "$0" ] || return 0

case "${1:-}" in
  install) shift; cmd_install "$@";;
  build) need_conf; build;;   # used by auto-update
  rebuild) need_conf; build; systemctl --user restart cowork-server.service; systemctl --user try-restart cowork-pool.service;;
  person) shift; cmd_person "$@";;
  pool) shift; cmd_pool "$@";;
  copilot-login) cmd_copilot_login;;
  copilot-sync) cmd_copilot_sync;;
  voice) cmd_voice;;
  tailscale-serve) cmd_tailscale_serve;;
  auto-update) shift; cmd_auto_update "$@";;
  status) systemctl --user --no-pager status cowork-dex cowork-server cowork-pool 2>/dev/null | grep -E '●|Active:' || true
    systemctl --user --no-pager list-timers cowork-update.timer 2>/dev/null | grep cowork-update || echo "Automatic updates are off.";;
  logs) journalctl --user --no-pager -n 80 -u "cowork-${2:-server}";;
  stop) systemctl --user stop cowork-update.timer cowork-pool cowork-server cowork-dex 2>/dev/null || true;;
  start) cmd_start;;
  uninstall)
    systemctl --user disable --now cowork-update.timer cowork-pool cowork-server cowork-dex 2>/dev/null || true
    podman ps -aq --filter label=cowork.pool | xargs -r podman rm -f >/dev/null
    podman volume ls -q --filter label=cowork.pool | xargs -r podman volume rm >/dev/null
    rm -f "$UNITS"/cowork-{dex,server,pool,update}.service "$UNITS"/cowork-update.timer; systemctl --user daemon-reload
    echo "Services and sandboxes removed. Data is still in $DATA and settings in $CONF: delete them to start again.";;
  *) sed -n '2,17p' "$0" | sed 's/^# \{0,1\}//'; exit 2;;
esac
