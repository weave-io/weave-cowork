#!/usr/bin/env bash
# Checks cowork-host.sh without installing anything: each check sources the script in a scratch HOME,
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

# A systemctl that writes each call to $HOME/systemctl.log, and says cowork-pool is enabled only when POOL_ENABLED=1
# (every other unit, such as the update timer, is enabled).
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

start_brings_back_the_update_timer_when_updates_are_on() {
  configure --url https://cowork.example.com
  record_systemctl
  cmd_start
  expect_line "$HOME/systemctl.log" "--user start cowork-update.timer"
}

# ---- updates from main ----

MAIN_PASSED='{"check_runs":[
  {"name":".NET build and test","status":"completed","conclusion":"success","started_at":"2026-12-03T10:00:00Z"},
  {"name":"Web type check, test and build","status":"completed","conclusion":"success","started_at":"2026-12-03T10:00:00Z"}]}'
MAIN_STILL_RUNNING='{"check_runs":[
  {"name":".NET build and test","status":"in_progress","conclusion":null,"started_at":"2026-12-03T10:00:00Z"},
  {"name":"Web type check, test and build","status":"completed","conclusion":"success","started_at":"2026-12-03T10:00:00Z"}]}'
MAIN_NOT_STARTED='{"check_runs":[
  {"name":"Web type check, test and build","status":"completed","conclusion":"success","started_at":"2026-12-03T10:00:00Z"}]}'
MAIN_FAILED='{"check_runs":[
  {"name":".NET build and test","status":"completed","conclusion":"failure","started_at":"2026-12-03T10:00:00Z"},
  {"name":"Web type check, test and build","status":"completed","conclusion":"success","started_at":"2026-12-03T10:00:00Z"}]}'
MAIN_DOCS_ONLY='{"check_runs":[
  {"name":".NET build and test","status":"completed","conclusion":"skipped","started_at":"2026-12-03T10:00:00Z"},
  {"name":"Web type check, test and build","status":"completed","conclusion":"skipped","started_at":"2026-12-03T10:00:00Z"}]}'
MAIN_FAILED_THEN_PASSED_ON_A_RERUN='{"check_runs":[
  {"name":".NET build and test","status":"completed","conclusion":"failure","started_at":"2026-12-03T10:00:00Z"},
  {"name":".NET build and test","status":"completed","conclusion":"success","started_at":"2026-12-03T10:30:00Z"},
  {"name":"Web type check, test and build","status":"completed","conclusion":"success","started_at":"2026-12-03T10:00:00Z"}]}'

MAIN_CANCELLED_BY_A_NEWER_PUSH='{"check_runs":[
  {"name":".NET build and test","status":"completed","conclusion":"cancelled","started_at":"2026-12-03T10:00:00Z"},
  {"name":"Web type check, test and build","status":"completed","conclusion":"success","started_at":"2026-12-03T10:00:00Z"}]}'
NO_CHECKS='{"check_runs":[]}'

expect_ci_state() {   # expect_ci_state <check runs JSON> <state>
  local got; got="$(echo "$1" | ci_state)"
  [ "$got" = "$2" ] || { echo "expected $2, got $got"; return 1; }
}

# A host running a build of <commit>, with one post in its database. REPO is a scratch folder, so nothing touches a real clone.
a_host_on() {
  REPO="$HOME/repo"; mkdir -p "$REPO" "$DATA/app" "$DATA/runner" "$DATA/data/keys"
  echo "$1" > "$DATA/app/.cowork-commit"
  echo "<key/>" > "$DATA/data/keys/key-1.xml"   # the key ring that encrypts the database's secrets
  python3 -c 'import sqlite3, sys; c = sqlite3.connect(sys.argv[1]); c.execute("create table posts(text)"); c.execute("insert into posts values (?)", ("before the update",)); c.commit()' "$DATA/data/cowork.db"
  # Its build of the next commit moves the running one aside, as build does, and writes to the database, as a migration
  # would. (Defined here, after the script was sourced, so they replace the script's own.)
  build_commit() {
    mv "$DATA/app" "$DATA/app.prev"; mv "$DATA/runner" "$DATA/runner.prev"; mkdir -p "$DATA/app" "$DATA/runner"
    echo "$1" > "$DATA/app/.cowork-commit"
    python3 -c 'import sqlite3, sys; c = sqlite3.connect(sys.argv[1]); c.execute("insert into posts values (?)", ("written by the new build",)); c.commit()' "$DATA/data/cowork.db"
    echo "<key/>" > "$DATA/data/keys/key-2.xml"   # and its server may add a key to the key ring
  }
  restart_server() { :; }
}
keys() { ls "$DATA/data/keys" | tr '\n' ' '; }
posts() { python3 -c 'import sqlite3, sys; print(" | ".join(r[0] for r in sqlite3.connect(sys.argv[1]).execute("select text from posts")))' "$DATA/data/cowork.db"; }

# Main with four commits, in a scratch repository; GitHub's answers come from files the check writes.
a_main_of_four_commits() {
  REPO="$HOME/repo"; git init -q "$REPO"; mkdir -p "$DATA"
  git -C "$REPO" -c user.name=Rosa -c user.email=rosa@lumen.example commit -q --allow-empty -m "first"
  git -C "$REPO" -c user.name=Rosa -c user.email=rosa@lumen.example commit -q --allow-empty -m "second"
  git -C "$REPO" -c user.name=Rosa -c user.email=rosa@lumen.example commit -q --allow-empty -m "third"
  git -C "$REPO" -c user.name=Rosa -c user.email=rosa@lumen.example commit -q --allow-empty -m "fourth"
  git -C "$REPO" update-ref refs/remotes/origin/main HEAD
  check_runs() { cat "$HOME/checks-$1.json"; }
}
commit() { git -C "$REPO" rev-parse "HEAD~$1"; }   # 0 is the newest
checks_of() { echo "$2" > "$HOME/checks-$(commit "$1").json"; }   # checks_of <commit> <check runs JSON>

when_main_s_newest_commit_is_still_being_checked_the_one_before_that_passed_is_picked() {
  a_main_of_four_commits
  checks_of 0 "$MAIN_STILL_RUNNING"; checks_of 1 "$MAIN_PASSED"
  [ "$(pick_target "$(commit 3)")" = "$(commit 1)" ] || { echo "picked $(pick_target "$(commit 3)")"; return 1; }
}

when_nothing_newer_than_the_running_commit_passed_nothing_is_picked() {
  a_main_of_four_commits
  checks_of 0 "$MAIN_STILL_RUNNING"; checks_of 1 "$MAIN_FAILED"; checks_of 2 "$MAIN_PASSED"
  [ -z "$(pick_target "$(commit 2)" 2>/dev/null)" ] || { echo "picked something"; return 1; }
}

a_commit_that_failed_to_update_before_is_not_picked_again() {
  a_main_of_four_commits
  checks_of 0 "$MAIN_PASSED"; checks_of 1 "$MAIN_PASSED"
  commit 0 > "$DATA/update-failed"
  [ "$(pick_target "$(commit 3)")" = "$(commit 1)" ] || { echo "picked $(pick_target "$(commit 3)")"; return 1; }
}

a_commit_whose_checks_failed_is_logged_once() {
  a_main_of_four_commits
  checks_of 0 "$MAIN_FAILED"; checks_of 1 "$MAIN_STILL_RUNNING"
  pick_target "$(commit 2)" >/dev/null 2>&1
  pick_target "$(commit 2)" >/dev/null 2>&1
  [ "$(grep -c "failed its checks" "$DATA/updates.log")" -eq 1 ] || { cat "$DATA/updates.log"; return 1; }
}

the_checks_of_main_passed_is_green() { expect_ci_state "$MAIN_PASSED" green; }
a_check_still_running_is_pending() { expect_ci_state "$MAIN_STILL_RUNNING" pending; }
a_check_not_started_is_pending() { expect_ci_state "$MAIN_NOT_STARTED" pending; }
a_failed_check_is_failed() { expect_ci_state "$MAIN_FAILED" failed; }
skipped_checks_of_a_docs_only_change_are_green() { expect_ci_state "$MAIN_DOCS_ONLY" green; }
a_rerun_that_passed_is_green() { expect_ci_state "$MAIN_FAILED_THEN_PASSED_ON_A_RERUN" green; }

a_check_cancelled_by_a_newer_push_is_cancelled() { expect_ci_state "$MAIN_CANCELLED_BY_A_NEWER_PUSH" cancelled; }
a_commit_with_no_checks_has_none() { expect_ci_state "$NO_CHECKS" none; }

a_commit_with_no_checks_below_main_s_newest_is_passed_over() {
  a_main_of_four_commits
  checks_of 0 "$MAIN_STILL_RUNNING"; checks_of 1 "$NO_CHECKS"; checks_of 2 "$MAIN_PASSED"
  [ "$(pick_target "$(commit 3)")" = "$(commit 2)" ] || { echo "picked $(pick_target "$(commit 3)")"; return 1; }
}

main_s_newest_commit_with_no_checks_yet_is_waited_for() {
  a_main_of_four_commits
  checks_of 0 "$NO_CHECKS"; checks_of 1 "$MAIN_PASSED"
  pick_target "$(commit 3)" >/dev/null
  checks_of 0 "$MAIN_PASSED"
  [ "$(pick_target "$(commit 3)")" = "$(commit 0)" ] || { echo "picked $(pick_target "$(commit 3)")"; return 1; }
}

a_commit_cancelled_by_a_newer_push_is_not_logged_as_failed() {
  a_main_of_four_commits
  checks_of 0 "$MAIN_CANCELLED_BY_A_NEWER_PUSH"; checks_of 1 "$MAIN_PASSED"
  pick_target "$(commit 3)" >/dev/null 2>&1
  [ ! -s "$DATA/updates.log" ] || { cat "$DATA/updates.log"; return 1; }
}

a_backup_keeps_only_the_newest_ten() {
  a_host_on aaaaaaa
  mkdir -p "$DATA/backups"; touch "$DATA/backups/2026120"{1..9}"T000000Z-aaaaaaa.db" "$DATA/backups/2026121"{0..2}"T000000Z-aaaaaaa.db"
  backup_db 20261213T000000Z-aaaaaaa
  [ "$(ls "$DATA/backups" | wc -l)" -eq 10 ] || { echo "expected 10 backups:"; ls "$DATA/backups"; return 1; }
  [ ! -e "$DATA/backups/20261203T000000Z-aaaaaaa.db" ] || { echo "the third oldest backup is still there"; return 1; }
}

an_update_that_comes_up_healthy_runs_the_new_build() {
  a_host_on aaaaaaa
  server_healthy() { return 0; }
  update_to aaaaaaa bbbbbbb
  [ "$(built_commit)" = bbbbbbb ] || { echo "running $(built_commit)"; return 1; }
}

an_update_that_comes_up_healthy_says_so() {
  a_host_on aaaaaaa
  server_healthy() { return 0; }
  update_to aaaaaaa bbbbbbb >/dev/null
  grep -q "Updated to bbbbbbb" "$DATA/updates.log" || { cat "$DATA/updates.log"; return 1; }
}

an_update_that_isnt_healthy_goes_back_to_the_previous_build() {
  a_host_on aaaaaaa
  server_healthy() { [ "$(built_commit)" = aaaaaaa ]; }
  update_to aaaaaaa bbbbbbb >/dev/null 2>&1 || true
  [ "$(built_commit)" = aaaaaaa ] || { echo "running $(built_commit)"; return 1; }
}

an_update_that_isnt_healthy_goes_back_to_the_previous_database() {
  a_host_on aaaaaaa
  server_healthy() { [ "$(built_commit)" = aaaaaaa ]; }
  update_to aaaaaaa bbbbbbb >/dev/null 2>&1 || true
  [ "$(posts)" = "before the update" ] || { echo "the database has: $(posts)"; return 1; }
}

an_update_that_isnt_healthy_says_it_is_still_on_the_previous_commit() {
  a_host_on aaaaaaa
  server_healthy() { [ "$(built_commit)" = aaaaaaa ]; }
  update_to aaaaaaa bbbbbbb >/dev/null 2>&1 || true
  grep -q "Update failed, still on aaaaaaa" "$DATA/updates.log" || { cat "$DATA/updates.log"; return 1; }
}

an_update_that_isnt_healthy_keeps_the_key_ring_with_every_key() {
  a_host_on aaaaaaa
  server_healthy() { [ "$(built_commit)" = aaaaaaa ]; }
  update_to aaaaaaa bbbbbbb >/dev/null 2>&1 || true
  [ "$(keys)" = "key-1.xml key-2.xml " ] || { echo "the key ring has: $(keys)"; return 1; }
}

a_backup_holds_the_database_and_not_the_key_ring() {
  a_host_on aaaaaaa
  backup_db 20261204T000000Z-aaaaaaa
  [ "$(ls "$DATA/backups")" = "20261204T000000Z-aaaaaaa.db" ] || { echo "backups:"; ls -R "$DATA/backups"; return 1; }
}

# ---- packages: a host installed before a package was added still gets told about it ----

# dpkg-query, as if every package install puts in is installed except the ones in $NOT_INSTALLED.
packages_installed_except() {
  NOT_INSTALLED="$*"
  dpkg-query() {
    local p="${@: -1}"
    case " $NOT_INSTALLED " in *" $p "*) echo "unknown ok not-installed";; *) echo "install ok installed";; esac
  }
}

install_puts_in_bzip2_which_gvisor_s_release_needs() {
  case " ${HOST_PACKAGES[*]} " in *" bzip2 "*) ;; *) echo "HOST_PACKAGES has: ${HOST_PACKAGES[*]}"; return 1;; esac
}

# A scratch REPO whose every build step (bun, dotnet, the sandbox scripts) only writes its name to $HOME/built.log.
a_repo_whose_build_steps_are_recorded() {
  REPO="$HOME/repo"; mkdir -p "$REPO/web" "$REPO/deploy/sandbox"
  local step; for step in build.sh fetch-opencode.sh fetch-gvisor.sh; do
    printf '#!/usr/bin/env bash\necho %s >> "$HOME/built.log"\n' "$step" > "$REPO/deploy/sandbox/$step"; chmod +x "$REPO/deploy/sandbox/$step"
  done
  bun() { echo "bun $*" >> "$HOME/built.log"; }
  dotnet() { echo "dotnet $*" >> "$HOME/built.log"; }
}

a_build_on_a_host_missing_a_package_fails_naming_it() {
  configure --url https://cowork.example.com
  a_repo_whose_build_steps_are_recorded
  packages_installed_except bzip2
  expect_fails_saying "sudo apt-get install -y bzip2" build
}

a_build_on_a_host_missing_a_package_stops_before_building() {
  configure --url https://cowork.example.com
  a_repo_whose_build_steps_are_recorded
  packages_installed_except bzip2
  (build) >/dev/null 2>&1 || true
  [ ! -e "$HOME/built.log" ] || { echo "it built:"; cat "$HOME/built.log"; return 1; }
}

an_update_builds_with_the_build_steps_of_the_commit_it_updates_to() {
  REPO="$HOME/repo"; git init -q "$REPO"; mkdir -p "$REPO/deploy/single-host" "$DATA"
  printf '#!/usr/bin/env bash\necho "built by the new commit" > "$HOME/built.log"\n' > "$REPO/deploy/single-host/cowork-host.sh"
  git -C "$REPO" add -A
  git -C "$REPO" -c user.name=Rosa -c user.email=rosa@lumen.example commit -q -m "new build steps"
  build_commit "$(git -C "$REPO" rev-parse HEAD)" >/dev/null 2>&1 || true
  [ "$(cat "$HOME/built.log" 2>/dev/null)" = "built by the new commit" ] || { echo "the new commit's build didn't run"; return 1; }
}

fetch_gvisor_without_bzip2_says_to_install_it() {
  mkdir -p "$HOME/bin"; ln -s "$(command -v uname)" "$HOME/bin/uname"   # a PATH with no bzip2 on it
  expect_fails_saying "sudo apt-get install bzip2" env PATH="$HOME/bin" "$BASH" "$(dirname "$SCRIPT")/../sandbox/fetch-gvisor.sh" "$HOME/.local/bin"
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
check "Start brings back the update timer when updates are on" start_brings_back_the_update_timer_when_updates_are_on

check "Main's checks all passed: green" the_checks_of_main_passed_is_green
check "A check still running: pending" a_check_still_running_is_pending
check "A check not started yet: pending" a_check_not_started_is_pending
check "A failed check: failed" a_failed_check_is_failed
check "Skipped checks of a docs-only change: green" skipped_checks_of_a_docs_only_change_are_green
check "A rerun that passed: green" a_rerun_that_passed_is_green
check "When main's newest commit is still being checked, the one before that passed is picked" when_main_s_newest_commit_is_still_being_checked_the_one_before_that_passed_is_picked
check "When nothing newer than the running commit passed, nothing is picked" when_nothing_newer_than_the_running_commit_passed_nothing_is_picked
check "A commit that failed to update before isn't picked again" a_commit_that_failed_to_update_before_is_not_picked_again
check "A commit whose checks failed is logged once" a_commit_whose_checks_failed_is_logged_once
check "A check cancelled by a newer push: cancelled" a_check_cancelled_by_a_newer_push_is_cancelled
check "A commit with no checks: none" a_commit_with_no_checks_has_none
check "A commit with no checks below main's newest is passed over" a_commit_with_no_checks_below_main_s_newest_is_passed_over
check "Main's newest commit with no checks yet is waited for" main_s_newest_commit_with_no_checks_yet_is_waited_for
check "A commit cancelled by a newer push isn't logged as failed" a_commit_cancelled_by_a_newer_push_is_not_logged_as_failed
check "A backup keeps only the newest ten" a_backup_keeps_only_the_newest_ten
check "An update that comes up healthy runs the new build" an_update_that_comes_up_healthy_runs_the_new_build
check "An update that comes up healthy says so" an_update_that_comes_up_healthy_says_so
check "An update that isn't healthy goes back to the previous build" an_update_that_isnt_healthy_goes_back_to_the_previous_build
check "An update that isn't healthy goes back to the previous database" an_update_that_isnt_healthy_goes_back_to_the_previous_database
check "An update that isn't healthy says it's still on the previous commit" an_update_that_isnt_healthy_says_it_is_still_on_the_previous_commit
check "An update that isn't healthy keeps the key ring, with every key" an_update_that_isnt_healthy_keeps_the_key_ring_with_every_key
check "A backup holds the database and not the key ring" a_backup_holds_the_database_and_not_the_key_ring

check "Install puts in bzip2, which gVisor's release needs" install_puts_in_bzip2_which_gvisor_s_release_needs
check "A build on a host missing a package fails, naming it" a_build_on_a_host_missing_a_package_fails_naming_it
check "A build on a host missing a package stops before building" a_build_on_a_host_missing_a_package_stops_before_building
check "An update builds with the build steps of the commit it updates to" an_update_builds_with_the_build_steps_of_the_commit_it_updates_to
check "fetch-gvisor without bzip2 says to install it" fetch_gvisor_without_bzip2_says_to_install_it

echo "$passed passed, $failed failed"
[ "$failed" -eq 0 ]
