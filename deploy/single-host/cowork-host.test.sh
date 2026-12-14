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
  REPO="$HOME/repo"; HOST_COMMIT="$1"; mkdir -p "$REPO" "$DATA/app" "$DATA/runner" "$DATA/data/keys"
  echo "$1" > "$DATA/app/.cowork-commit"
  echo "<key/>" > "$DATA/data/keys/key-1.xml"   # the key ring that encrypts the database's secrets
  python3 -c 'import sqlite3, sys; c = sqlite3.connect(sys.argv[1]); c.execute("create table posts(text)"); c.commit()' "$DATA/data/cowork.db"
  a_post "before the update"
  # (Defined here, after the script was sourced, so they replace the script's own.)
  build_commit() { the_new_build "$1"; }
  server_healthy() { return 0; }
  # A server that starts on a new build runs its migrations, which write to the database, and may add a key to the key ring.
  restart_server() {
    [ "$(built_commit)" != "$HOST_COMMIT" ] || return 0
    a_post "written by the new build"; echo "<key/>" > "$DATA/data/keys/key-2.xml"
  }
}
# The build of <commit>, as build does it: the running build moves aside and the new one takes its place.
the_new_build() {
  mv "$DATA/app" "$DATA/app.prev"; mv "$DATA/runner" "$DATA/runner.prev"; mkdir -p "$DATA/app" "$DATA/runner"
  echo "$1" > "$DATA/app/.cowork-commit"
}
a_post() {   # the running server takes a post
  python3 -c 'import sqlite3, sys; c = sqlite3.connect(sys.argv[1]); c.execute("insert into posts values (?)", (sys.argv[2],)); c.commit()' "$DATA/data/cowork.db" "$1"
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

a_backup_that_cant_be_written_fails_even_where_errors_dont_stop_the_script() {
  a_host_on aaaaaaa
  mkdir -p "$DATA/backups/20261213T000000Z-aaaaaaa.db"   # a folder where the backup goes, so sqlite can't write it
  touch "$DATA/backups/20261201T000000Z-aaaaaaa.db"      # and an older backup, so the clean-up after it succeeds
  expect_fails_saying "unable to open database" backup_db 20261213T000000Z-aaaaaaa
}

a_backup_holds_the_database_and_not_the_key_ring() {
  a_host_on aaaaaaa
  backup_db 20261204T000000Z-aaaaaaa
  [ "$(ls "$DATA/backups")" = "20261204T000000Z-aaaaaaa.db" ] || { echo "backups:"; ls -R "$DATA/backups"; return 1; }
}

# ---- an update's build takes minutes, and the running server keeps taking posts meanwhile ----

an_update_whose_build_fails_keeps_what_was_posted_while_it_built() {
  a_host_on aaaaaaa
  build_commit() { a_post "posted while the update built"; return 1; }
  update_to aaaaaaa bbbbbbb >/dev/null 2>&1 || true
  [ "$(posts)" = "before the update | posted while the update built" ] || { echo "the database has: $(posts)"; return 1; }
}

an_update_whose_build_fails_leaves_the_server_running() {
  a_host_on aaaaaaa
  record_systemctl
  build_commit() { return 1; }
  update_to aaaaaaa bbbbbbb >/dev/null 2>&1 || true
  ! grep -E -- "--user (stop|restart) cowork-server" "$HOME/systemctl.log" 2>/dev/null || { echo "the server was stopped"; return 1; }
}

an_update_whose_build_fails_after_moving_the_running_build_aside_puts_it_back() {
  a_host_on aaaaaaa
  build_commit() { the_new_build "$1"; return 1; }
  update_to aaaaaaa bbbbbbb >/dev/null 2>&1 || true
  [ "$(built_commit)" = aaaaaaa ] || { echo "running $(built_commit)"; return 1; }
}

an_update_whose_build_fails_says_so_and_that_it_is_still_on_the_previous_commit() {
  a_host_on aaaaaaa
  build_commit() { return 1; }
  update_to aaaaaaa bbbbbbb >/dev/null 2>&1 || true
  grep -q "bbbbbbb didn't build; still on aaaaaaa" "$DATA/updates.log" || { cat "$DATA/updates.log"; return 1; }
}

an_update_whose_build_fails_is_not_tried_again() {
  a_host_on aaaaaaa
  build_commit() { return 1; }
  update_to aaaaaaa bbbbbbb >/dev/null 2>&1 || true
  [ "$(cat "$DATA/update-failed")" = bbbbbbb ] || { echo "update-failed has: $(cat "$DATA/update-failed" 2>/dev/null)"; return 1; }
}

an_update_that_isnt_healthy_keeps_what_was_posted_while_it_built() {
  a_host_on aaaaaaa
  build_commit() { a_post "posted while the update built"; the_new_build "$1"; }
  server_healthy() { [ "$(built_commit)" = aaaaaaa ]; }
  update_to aaaaaaa bbbbbbb >/dev/null 2>&1 || true
  [ "$(posts)" = "before the update | posted while the update built" ] || { echo "the database has: $(posts)"; return 1; }
}

an_update_backs_up_the_database_with_the_server_stopped() {
  a_host_on aaaaaaa
  record_systemctl
  backup_db() { echo "backup" >> "$HOME/systemctl.log"; }
  server_healthy() { return 0; }
  update_to aaaaaaa bbbbbbb >/dev/null
  [ "$(grep -E -- "cowork-server|backup" "$HOME/systemctl.log" | head -2 | tr '\n' ' ')" = "--user stop cowork-server.service backup " ] \
    || { echo "in this order:"; cat "$HOME/systemctl.log"; return 1; }
}

an_update_whose_backup_fails_goes_back_to_the_previous_build() {
  a_host_on aaaaaaa
  backup_db() { return 1; }
  server_healthy() { [ "$(built_commit)" = aaaaaaa ]; }
  update_to aaaaaaa bbbbbbb >/dev/null 2>&1 || true
  [ "$(built_commit)" = aaaaaaa ] || { echo "running $(built_commit)"; return 1; }
}

an_update_whose_backup_fails_starts_the_server_again() {
  a_host_on aaaaaaa
  record_systemctl
  backup_db() { return 1; }
  restart_server() { echo "restart_server" >> "$HOME/systemctl.log"; }
  update_to aaaaaaa bbbbbbb >/dev/null 2>&1 || true
  [ "$(tail -1 "$HOME/systemctl.log")" = restart_server ] || { echo "last:"; cat "$HOME/systemctl.log"; return 1; }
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

# build, in a process of its own as an update runs it, on a host running a build of aaaaaaa, whose gVisor step fails.
a_build_whose_gvisor_step_fails() {
  configure --url https://cowork.example.com
  a_repo_whose_build_steps_are_recorded
  printf '#!/usr/bin/env bash\nexit 1\n' > "$REPO/deploy/sandbox/fetch-gvisor.sh"
  dotnet() { mkdir -p "${@: -4:1}"; }   # dotnet publish … -o <folder> --nologo -v quiet
  packages_installed_except
  mkdir -p "$DATA/app" "$DATA/runner"; echo aaaaaaa > "$DATA/app/.cowork-commit"
  export -f bun dotnet dpkg-query; export NOT_INSTALLED
  COWORK_HOST_REPO="$REPO" bash "$SCRIPT" build >/dev/null 2>&1 || true
}

a_build_that_fails_leaves_the_running_build_in_place() {
  a_build_whose_gvisor_step_fails
  [ "$(built_commit)" = aaaaaaa ] || { echo "app/ holds: $(built_commit)"; ls "$DATA"; return 1; }
}

a_build_that_finishes_keeps_the_running_build_as_the_previous_one() {
  a_build_whose_gvisor_step_fails
  printf '#!/usr/bin/env bash\nexit 0\n' > "$REPO/deploy/sandbox/fetch-gvisor.sh"
  COWORK_HOST_REPO="$REPO" bash "$SCRIPT" build >/dev/null 2>&1
  [ "$(cat "$DATA/app.prev/.cowork-commit")" = aaaaaaa ] || { echo "app.prev holds: $(cat "$DATA/app.prev/.cowork-commit" 2>/dev/null)"; return 1; }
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

# ---- telling the server what the updater did (Hosting) ----

# A server that took the updater's token: curl writes each report's body to $HOME/reports.log (one JSON object a line), with what the
# database held when it arrived; REPORTS_FAIL=1 makes the server unreachable.
a_server_listening_for_reports() {
  mkdir -p "$DATA/data"; echo "0123456789abcdef" > "$DATA/data/updater.token"
  curl() {
    local a prev="" auth=""
    for a in "$@"; do [ "$prev" = -H ] && case "$a" in @*) auth="$(cat "${a#@}")";; esac; prev="$a"; done
    [ "${REPORTS_FAIL:-}" != 1 ] || return 7
    python3 -c 'import json, sys; o = json.loads(sys.stdin.read()); o["_auth"] = sys.argv[1]; o["_posts"] = sys.argv[2]; print(json.dumps(o))' \
      "$auth" "$(posts 2>/dev/null || true)" >> "$HOME/reports.log"
  }
}
reports() { python3 -c 'import json, sys; print(" ".join(json.loads(l)["report"] for l in open(sys.argv[1])))' "$HOME/reports.log" 2>/dev/null; }
last_report() {   # last_report <field>: that field of the last report
  python3 -c 'import json, sys; v = json.loads(open(sys.argv[1]).readlines()[-1]).get(sys.argv[2]); print(json.dumps(v) if not isinstance(v, str) else v)' "$HOME/reports.log" "$1"
}
expect_report() {   # expect_report <field> <value>
  local got; got="$(last_report "$1")"
  [ "$got" = "$2" ] || { echo "expected the last report's $1 to be '$2', it was '$got'; reports:"; cat "$HOME/reports.log"; return 1; }
}

reports_go_with_the_token_the_server_wrote() {
  a_host_on aaaaaaa; a_server_listening_for_reports
  update_to aaaaaaa bbbbbbb >/dev/null
  expect_report _auth "Authorization: Bearer 0123456789abcdef"
}

an_update_reports_that_it_started_and_then_that_it_updated() {
  a_host_on aaaaaaa; a_server_listening_for_reports
  update_to aaaaaaa bbbbbbb >/dev/null
  [ "$(reports)" = "started step updated" ] || { echo "reports: $(reports)"; return 1; }
}

# A build that gets through its four steps, saying each as build does.
a_build_that_says_its_steps() {
  build_commit() {
    printf '\n== [1/4] Building the web app from %s\n' "$REPO"; echo "vite v6 building for production…"
    printf '\n== [2/4] Building the server and the runner\n'
    printf '\n== [3/4] Building the sandbox image (OpenCode 2.4.1 from npm, checked)\n'
    printf '\n== [4/4] Installing gVisor (runsc), which the pool runs sandboxes under\n'
    the_new_build "$1"
  }
}
steps_reported() {   # each step report: "<step> <number>/<of>"
  python3 -c '
import json, sys
for l in open(sys.argv[1]):
    o = json.loads(l)
    if o["report"] == "step": print(o["step"], "%s/%s" % (o.get("number"), o.get("of")))' "$HOME/reports.log"
}

an_update_reports_each_step_of_its_build_as_it_reaches_it() {
  a_host_on aaaaaaa; a_server_listening_for_reports; a_build_that_says_its_steps
  update_to aaaaaaa bbbbbbb >/dev/null
  [ "$(steps_reported | head -4)" = "Building the web app 1/5
Building the server and the runner 2/5
Building the sandbox image 3/5
Installing gVisor 4/5" ] || { echo "step reports:"; steps_reported; return 1; }
}

an_update_s_last_step_is_the_switch_to_the_new_version() {
  a_host_on aaaaaaa; a_server_listening_for_reports; a_build_that_says_its_steps
  update_to aaaaaaa bbbbbbb >/dev/null
  [ "$(steps_reported | tail -1)" = "Switching to the new version 5/5" ] || { echo "step reports:"; steps_reported; return 1; }
}

an_update_reports_the_switch_before_the_server_stops() {
  a_host_on aaaaaaa; a_build_that_says_its_steps
  report() { echo "report $*" >> "$HOME/order.log"; }
  systemctl() { [ "$*" != "--user stop cowork-server.service" ] || echo "the server stopped" >> "$HOME/order.log"; }
  update_to aaaaaaa bbbbbbb >/dev/null
  grep -B1 -xF "the server stopped" "$HOME/order.log" | head -1 | grep -qF "step=Switching to the new version" || { cat "$HOME/order.log"; return 1; }
}

an_update_whose_build_says_no_numbers_reports_its_switch_without_one() {
  a_host_on aaaaaaa; a_server_listening_for_reports
  update_to aaaaaaa bbbbbbb >/dev/null
  [ "$(steps_reported)" = "Switching to the new version None/None" ] || { echo "step reports:"; steps_reported; return 1; }
}

an_update_goes_on_when_its_steps_cant_be_told() {
  a_host_on aaaaaaa; a_server_listening_for_reports; a_build_that_says_its_steps
  REPORTS_FAIL=1 update_to aaaaaaa bbbbbbb >/dev/null 2>&1
  [ "$(built_commit)" = bbbbbbb ] || { echo "running $(built_commit)"; return 1; }
}

an_update_keeps_its_build_s_output_in_its_log() {
  a_host_on aaaaaaa; a_build_that_says_its_steps
  update_to aaaaaaa bbbbbbb >/dev/null
  grep -qxF "vite v6 building for production…" "$DATA/update-build.log" || { cat "$DATA/update-build.log"; return 1; }
}

a_build_says_each_of_its_four_steps_with_its_number() {
  configure --url https://cowork.example.com
  a_repo_whose_build_steps_are_recorded
  dotnet() { mkdir -p "${@: -4:1}"; }   # dotnet publish … -o <folder> --nologo -v quiet
  packages_installed_except
  build > "$HOME/build.out" 2>&1
  [ "$(grep '^== ' "$HOME/build.out" | cut -c1-11)" = "== [1/4] Bu
== [2/4] Bu
== [3/4] Bu
== [4/4] In" ] || { cat "$HOME/build.out"; return 1; }
}

an_update_whose_build_fails_reports_the_step_it_failed_at() {
  a_host_on aaaaaaa; a_server_listening_for_reports
  build_commit() { printf '== [3/4] Building the sandbox image (OpenCode 2.4.1 from npm, checked)\ntar (child): bzip2: Cannot exec\n'; return 1; }
  update_to aaaaaaa bbbbbbb >/dev/null 2>&1 || true
  expect_report step "Building the sandbox image"
}

an_update_whose_build_fails_reports_the_last_lines_of_its_output() {
  a_host_on aaaaaaa; a_server_listening_for_reports
  build_commit() { printf '== Building the sandbox image (OpenCode 2.4.1 from npm, checked)\ntar (child): bzip2: Cannot exec\n'; return 1; }
  update_to aaaaaaa bbbbbbb >/dev/null 2>&1 || true
  expect_report output "== Building the sandbox image (OpenCode 2.4.1 from npm, checked)
tar (child): bzip2: Cannot exec"
}

an_update_whose_build_fails_reports_that_the_server_was_left_alone() {
  a_host_on aaaaaaa; a_server_listening_for_reports
  build_commit() { return 1; }
  update_to aaaaaaa bbbbbbb >/dev/null 2>&1 || true
  expect_report wentBack false
}

an_update_that_isnt_healthy_reports_the_failure_after_going_back() {
  a_host_on aaaaaaa; a_server_listening_for_reports
  server_healthy() { [ "$(built_commit)" = aaaaaaa ]; }
  update_to aaaaaaa bbbbbbb >/dev/null 2>&1 || true
  expect_report _posts "before the update"      # the database it restored, not the new build's
}

an_update_that_isnt_healthy_reports_that_it_went_back() {
  a_host_on aaaaaaa; a_server_listening_for_reports
  server_healthy() { [ "$(built_commit)" = aaaaaaa ]; }
  update_to aaaaaaa bbbbbbb >/dev/null 2>&1 || true
  [ "$(last_report report) $(last_report wentBack) $(last_report healthy)" = "failed true true" ] || { cat "$HOME/reports.log"; return 1; }
}

an_update_goes_on_when_the_server_cant_be_told() {
  a_host_on aaaaaaa; a_server_listening_for_reports
  REPORTS_FAIL=1 update_to aaaaaaa bbbbbbb >/dev/null 2>&1
  [ "$(built_commit)" = bbbbbbb ] || { echo "running $(built_commit)"; return 1; }
}

an_update_goes_on_when_the_server_has_no_token_for_the_updater() {
  a_host_on aaaaaaa
  update_to aaaaaaa bbbbbbb >/dev/null 2>&1
  [ "$(built_commit)" = bbbbbbb ] || { echo "running $(built_commit)"; return 1; }
}

what_main_has_counts_the_commits_ahead_and_those_that_passed() {
  a_main_of_four_commits; a_server_listening_for_reports
  checks_of 0 "$MAIN_STILL_RUNNING"; checks_of 1 "$MAIN_PASSED"; checks_of 2 "$MAIN_PASSED"
  report_main "$(commit 3)"
  [ "$(last_report behind) $(last_report passed) $(last_report newest)" = "3 2 $(commit 1)" ] || { cat "$HOME/reports.log"; return 1; }
}

what_main_has_when_the_server_runs_main_s_newest_is_nothing_behind() {
  a_main_of_four_commits; a_server_listening_for_reports
  report_main "$(commit 0)"
  [ "$(last_report behind) $(last_report passed) $(last_report newest)" = "0 0 null" ] || { cat "$HOME/reports.log"; return 1; }
}

turning_automatic_updates_off_tells_the_server() {
  configure --url https://cowork.example.com; REPO="$HOME/repo"; a_server_listening_for_reports
  cmd_auto_update off >/dev/null
  [ "$(last_report report) $(last_report automatic)" = "setup false" ] || { cat "$HOME/reports.log"; return 1; }
}

turning_automatic_updates_on_tells_the_server_how_to_see_the_log() {
  configure --url https://cowork.example.com; REPO="$HOME/repo"; a_server_listening_for_reports
  cmd_auto_update on >/dev/null
  expect_report logsCommand "~/repo/deploy/single-host/cowork-host.sh logs update"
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
check "A backup that can't be written fails, even where errors don't stop the script" a_backup_that_cant_be_written_fails_even_where_errors_dont_stop_the_script
check "A backup holds the database and not the key ring" a_backup_holds_the_database_and_not_the_key_ring

check "An update whose build fails keeps what was posted while it built" an_update_whose_build_fails_keeps_what_was_posted_while_it_built
check "An update whose build fails leaves the server running" an_update_whose_build_fails_leaves_the_server_running
check "An update whose build fails after moving the running build aside puts it back" an_update_whose_build_fails_after_moving_the_running_build_aside_puts_it_back
check "An update whose build fails says so, and that it's still on the previous commit" an_update_whose_build_fails_says_so_and_that_it_is_still_on_the_previous_commit
check "An update whose build fails isn't tried again" an_update_whose_build_fails_is_not_tried_again
check "An update that isn't healthy keeps what was posted while it built" an_update_that_isnt_healthy_keeps_what_was_posted_while_it_built
check "An update backs up the database with the server stopped" an_update_backs_up_the_database_with_the_server_stopped
check "An update whose backup fails goes back to the previous build" an_update_whose_backup_fails_goes_back_to_the_previous_build
check "An update whose backup fails starts the server again" an_update_whose_backup_fails_starts_the_server_again

check "Install puts in bzip2, which gVisor's release needs" install_puts_in_bzip2_which_gvisor_s_release_needs
check "A build on a host missing a package fails, naming it" a_build_on_a_host_missing_a_package_fails_naming_it
check "A build on a host missing a package stops before building" a_build_on_a_host_missing_a_package_stops_before_building
check "A build that fails leaves the running build in place" a_build_that_fails_leaves_the_running_build_in_place
check "A build that finishes keeps the running build as the previous one" a_build_that_finishes_keeps_the_running_build_as_the_previous_one
check "An update builds with the build steps of the commit it updates to" an_update_builds_with_the_build_steps_of_the_commit_it_updates_to
check "fetch-gvisor without bzip2 says to install it" fetch_gvisor_without_bzip2_says_to_install_it

check "Reports go with the token the server wrote" reports_go_with_the_token_the_server_wrote
check "An update reports that it started, and then that it updated" an_update_reports_that_it_started_and_then_that_it_updated
check "An update reports each step of its build as it reaches it" an_update_reports_each_step_of_its_build_as_it_reaches_it
check "An update's last step is the switch to the new version" an_update_s_last_step_is_the_switch_to_the_new_version
check "An update reports the switch before the server stops" an_update_reports_the_switch_before_the_server_stops
check "An update whose build says no numbers reports its switch without one" an_update_whose_build_says_no_numbers_reports_its_switch_without_one
check "An update goes on when its steps can't be told" an_update_goes_on_when_its_steps_cant_be_told
check "An update keeps its build's output in its log" an_update_keeps_its_build_s_output_in_its_log
check "A build says each of its four steps with its number" a_build_says_each_of_its_four_steps_with_its_number
check "An update whose build fails reports the step it failed at" an_update_whose_build_fails_reports_the_step_it_failed_at
check "An update whose build fails reports the last lines of its output" an_update_whose_build_fails_reports_the_last_lines_of_its_output
check "An update whose build fails reports that the server was left alone" an_update_whose_build_fails_reports_that_the_server_was_left_alone
check "An update that isn't healthy reports the failure after going back" an_update_that_isnt_healthy_reports_the_failure_after_going_back
check "An update that isn't healthy reports that it went back" an_update_that_isnt_healthy_reports_that_it_went_back
check "An update goes on when the server can't be told" an_update_goes_on_when_the_server_cant_be_told
check "An update goes on when the server has no token for the updater" an_update_goes_on_when_the_server_has_no_token_for_the_updater
check "What main has counts the commits ahead and those that passed" what_main_has_counts_the_commits_ahead_and_those_that_passed
check "What main has, when the server runs main's newest, is nothing behind" what_main_has_when_the_server_runs_main_s_newest_is_nothing_behind
check "Turning automatic updates off tells the server" turning_automatic_updates_off_tells_the_server
check "Turning automatic updates on tells the server how to see the log" turning_automatic_updates_on_tells_the_server_how_to_see_the_log

echo "$passed passed, $failed failed"
[ "$failed" -eq 0 ]
