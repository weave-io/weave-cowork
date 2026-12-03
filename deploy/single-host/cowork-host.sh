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
#   deploy/single-host/cowork-host.sh status | logs [server|dex|pool] | stop | start | uninstall
#
# What it sets up:
# - Dex (an OpenID Connect provider) with one sign-in per person you add; it listens on 127.0.0.1:5556 under <url>/dex.
#   Not with --oidc-authority: then the server signs people in through that provider and nothing serves <url>/dex.
# - The CoWork server on 127.0.0.1:5880, data in ~/.local/share/cowork-host/data, signing people in through Dex.
# - A pool (rootless podman) that starts a sandbox per thread from cowork-sandbox-opencode:2.4.1, built here.
# Nothing listens on a public interface. Put HTTPS in front that serves <url>/ from 127.0.0.1:5880 and <url>/dex from
# 127.0.0.1:5556/dex and sets X-Forwarded-Proto: for example `cowork-host.sh tailscale-serve` on a Tailscale node, or Caddy.
set -euo pipefail

REPO="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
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

build() {
  say "Building the web app, the server and the runner from $REPO"
  (cd "$REPO/web" && bun install --frozen-lockfile >/dev/null && bun run build >/dev/null)
  rm -rf "$DATA/app.new" "$DATA/runner.new"
  dotnet publish "$REPO/src/CoWork.Server/CoWork.Server.csproj" -c Release -o "$DATA/app.new" --nologo -v quiet
  dotnet publish "$REPO/src/CoWork.Runner/CoWork.Runner.csproj" -c Release -r linux-x64 --self-contained true \
    -p:PublishSingleFile=true -o "$DATA/runner.new" --nologo -v quiet
  rm -rf "$DATA/app" "$DATA/runner"; mv "$DATA/app.new" "$DATA/app"; mv "$DATA/runner.new" "$DATA/runner"
  say "Building the sandbox image (OpenCode 2.4.1 from npm, checked)"
  "$REPO/deploy/sandbox/build.sh"
  "$REPO/deploy/sandbox/fetch-opencode.sh" "$HOME/.local/bin/opencode"   # the host's own copy, for copilot-login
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

  say "Packages (sudo): podman, git, curl, python3-bcrypt, unzip; and lingering, so the services run without a login"
  sudo apt-get update -qq
  sudo DEBIAN_FRONTEND=noninteractive apt-get install -y -qq podman uidmap passt slirp4netns git curl ca-certificates python3-bcrypt unzip >/dev/null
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

# Sourced (as its check does), the script only defines its functions.
[ "${BASH_SOURCE[0]}" = "$0" ] || return 0

case "${1:-}" in
  install) shift; cmd_install "$@";;
  rebuild) need_conf; build; systemctl --user restart cowork-server.service; systemctl --user try-restart cowork-pool.service;;
  person) shift; cmd_person "$@";;
  pool) shift; cmd_pool "$@";;
  copilot-login) cmd_copilot_login;;
  copilot-sync) cmd_copilot_sync;;
  voice) cmd_voice;;
  tailscale-serve) cmd_tailscale_serve;;
  status) systemctl --user --no-pager status cowork-dex cowork-server cowork-pool 2>/dev/null | grep -E '●|Active:' || true;;
  logs) journalctl --user --no-pager -n 80 -u "cowork-${2:-server}";;
  stop) systemctl --user stop cowork-pool cowork-server cowork-dex 2>/dev/null || true;;
  start) cmd_start;;
  uninstall)
    systemctl --user disable --now cowork-pool cowork-server cowork-dex 2>/dev/null || true
    podman ps -aq --filter label=cowork.pool | xargs -r podman rm -f >/dev/null
    podman volume ls -q --filter label=cowork.pool | xargs -r podman volume rm >/dev/null
    rm -f "$UNITS"/cowork-{dex,server,pool}.service; systemctl --user daemon-reload
    echo "Services and sandboxes removed. Data is still in $DATA and settings in $CONF: delete them to start again.";;
  *) sed -n '2,16p' "$0" | sed 's/^# \{0,1\}//'; exit 2;;
esac
