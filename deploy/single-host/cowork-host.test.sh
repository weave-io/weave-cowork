#!/usr/bin/env bash
# Checks cowork-host.sh's sign-in settings without installing anything: each check sources the script in a scratch HOME,
# with systemctl stubbed out, and looks at the files it writes.  Run: bash deploy/single-host/cowork-host.test.sh
set -uo pipefail

SCRIPT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/cowork-host.sh"
failed=0 passed=0

# Runs one check in a subshell of its own: a fresh HOME, the script's functions, and no systemd.
check() {
  local name="$1"; shift
  local out
  if out="$(
    set -e
    HOME="$(mktemp -d)"; export HOME
    trap 'rm -rf "$HOME"' EXIT
    systemctl() { :; }
    . "$SCRIPT"
    "$@"
  )"; then passed=$((passed + 1)); echo "ok    $name"
  else failed=$((failed + 1)); echo "FAIL  $name"; [ -z "$out" ] || echo "$out" | sed 's/^/      /'
  fi
}

expect_line() {   # expect_line <file> <exact line>
  grep -qxF -- "$2" "$1" || { echo "expected '$2' in $1, which has:"; sed 's/^/  /' "$1"; return 1; }
}
expect_no_line() {   # expect_no_line <file> <line prefix>
  ! grep -q -- "^$2" "$1" || { echo "didn't expect '$2…' in $1"; return 1; }
}
expect_fails_saying() {   # expect_fails_saying <text> <command…>
  local text="$1" out; shift
  if out="$( ("$@") 2>&1 )"; then echo "expected '$*' to fail"; return 1; fi
  case "$out" in *"$text"*) ;; *) echo "expected the failure to say '$text', it said: $out"; return 1;; esac
}


an_install_with_no_provider_signs_people_in_through_dex() {
  configure --url https://cowork.example.com
  expect_line "$HOME/.config/cowork-host/server.env" "COWORK_OIDC__AUTHORITY=https://cowork.example.com/dex"
  expect_line "$HOME/.config/cowork-host/server.env" "COWORK_OIDC__CLIENTID=cowork"
}

an_install_with_a_provider_signs_people_in_through_it() {
  configure --url https://cowork.example.com --oidc-authority https://login.example.com/ \
    --oidc-client-id lumen-cowork --oidc-client-secret s3cret
  expect_line "$HOME/.config/cowork-host/server.env" "COWORK_OIDC__AUTHORITY=https://login.example.com"
  expect_line "$HOME/.config/cowork-host/server.env" "COWORK_OIDC__CLIENTID=lumen-cowork"
  expect_line "$HOME/.config/cowork-host/server.env" "COWORK_OIDC__CLIENTSECRET=s3cret"
}

the_provider_can_come_from_the_environment() {
  COWORK_HOST_OIDC_AUTHORITY=https://login.example.com COWORK_HOST_OIDC_CLIENT_ID=lumen-cowork \
    COWORK_HOST_OIDC_CLIENT_SECRET=s3cret configure --url https://cowork.example.com
  expect_line "$HOME/.config/cowork-host/server.env" "COWORK_OIDC__AUTHORITY=https://login.example.com"
  expect_line "$HOME/.config/cowork-host/server.env" "COWORK_OIDC__CLIENTSECRET=s3cret"
}

installing_again_without_options_keeps_the_provider() {
  configure --url https://cowork.example.com --oidc-authority https://login.example.com --oidc-client-id lumen-cowork --oidc-client-secret s3cret
  configure
  expect_line "$HOME/.config/cowork-host/server.env" "COWORK_OIDC__AUTHORITY=https://login.example.com"
  expect_line "$HOME/.config/cowork-host/server.env" "COWORK_OIDC__CLIENTSECRET=s3cret"
}

installing_again_with_dex_goes_back_to_dex() {
  configure --url https://cowork.example.com --oidc-authority https://login.example.com --oidc-client-id lumen-cowork
  configure --dex
  expect_line "$HOME/.config/cowork-host/server.env" "COWORK_OIDC__AUTHORITY=https://cowork.example.com/dex"
}

installing_again_keeps_the_voice_and_model_settings() {
  configure --url https://cowork.example.com
  echo "COWORK_COPILOT_AUTH=/somewhere/copilot-auth.json" >> "$HOME/.config/cowork-host/server.env"
  configure --oidc-authority https://login.example.com --oidc-client-id lumen-cowork
  expect_line "$HOME/.config/cowork-host/server.env" "COWORK_COPILOT_AUTH=/somewhere/copilot-auth.json"
}

with_a_provider_no_dex_service_is_written() {
  configure --url https://cowork.example.com --oidc-authority https://login.example.com --oidc-client-id lumen-cowork
  need_conf
  write_units
  [ ! -e "$HOME/.config/systemd/user/cowork-dex.service" ] || { echo "cowork-dex.service was written"; return 1; }
  [ -e "$HOME/.config/systemd/user/cowork-server.service" ] || { echo "cowork-server.service is missing"; return 1; }
}

with_dex_the_dex_service_is_written() {
  configure --url https://cowork.example.com
  need_conf
  write_units
  [ -e "$HOME/.config/systemd/user/cowork-dex.service" ] || { echo "cowork-dex.service is missing"; return 1; }
}

with_a_provider_person_add_says_to_add_people_there() {
  configure --url https://cowork.example.com --oidc-authority https://login.example.com --oidc-client-id lumen-cowork
  expect_fails_saying "People sign in through https://login.example.com" cmd_person add rosa@lumen.example "Rosa"
}

a_provider_needs_a_client_id() {
  expect_fails_saying "--oidc-client-id" configure --url https://cowork.example.com --oidc-authority https://login.example.com
}

a_provider_must_be_https() {
  expect_fails_saying "must be an https:// address" \
    configure --url https://cowork.example.com --oidc-authority http://login.example.com --oidc-client-id lumen-cowork
}

dex_and_a_provider_cant_both_be_chosen() {
  expect_fails_saying "Choose one" \
    configure --url https://cowork.example.com --dex --oidc-authority https://login.example.com --oidc-client-id lumen-cowork
}

# A systemctl that writes each call to $HOME/systemctl.log, and says cowork-pool is enabled only when POOL_ENABLED=1.
record_systemctl() {
  systemctl() {
    echo "$*" >> "$HOME/systemctl.log"
    case "$*" in *is-enabled*cowork-pool*) [ "${POOL_ENABLED:-}" = 1 ];; *) return 0;; esac
  }
}

start_brings_back_a_pool_that_was_set_up() {
  configure --url https://cowork.example.com
  record_systemctl
  POOL_ENABLED=1 cmd_start
  expect_line "$HOME/systemctl.log" "--user start cowork-pool"
}

start_leaves_alone_a_pool_that_was_never_set_up() {
  configure --url https://cowork.example.com
  record_systemctl
  POOL_ENABLED=0 cmd_start
  ! grep -xE -- "--user (start|restart) cowork-pool(\.service)?" "$HOME/systemctl.log" || { echo "started the pool"; return 1; }
}

check "An install with no provider signs people in through Dex" an_install_with_no_provider_signs_people_in_through_dex
check "An install with a provider signs people in through it" an_install_with_a_provider_signs_people_in_through_it
check "The provider can come from the environment" the_provider_can_come_from_the_environment
check "Installing again without options keeps the provider" installing_again_without_options_keeps_the_provider
check "Installing again with --dex goes back to Dex" installing_again_with_dex_goes_back_to_dex
check "Installing again keeps the voice and model settings" installing_again_keeps_the_voice_and_model_settings
check "With a provider, no Dex service is written" with_a_provider_no_dex_service_is_written
check "With Dex, the Dex service is written" with_dex_the_dex_service_is_written
check "With a provider, person add says to add people there" with_a_provider_person_add_says_to_add_people_there
check "A provider needs a client id" a_provider_needs_a_client_id
check "A provider must be https" a_provider_must_be_https
check "Dex and a provider can't both be chosen" dex_and_a_provider_cant_both_be_chosen
check "Start brings back a pool that was set up" start_brings_back_a_pool_that_was_set_up
check "Start leaves alone a pool that was never set up" start_leaves_alone_a_pool_that_was_never_set_up

echo "$passed passed, $failed failed"
[ "$failed" -eq 0 ]
