# Running CoWork on one machine: the runbook

How to look after a CoWork server set up with `deploy/single-host/cowork-host.sh`: where things live, the logs, backups,
updates and rolling back, and how to stop or remove it. The examples use `https://cowork.example.ts.net` for CoWork and
`https://login.example.ts.net:8443` for a sign-in provider of your own. Use your own addresses.

The script's own help is `deploy/single-host/cowork-host.sh` with no arguments.

## What runs where

Everything runs as **systemd user services** of the Linux user who ran `install`. That user has lingering on, so the
services run without anyone signed in. Nothing listens on a public interface. An HTTPS proxy in front serves the
address people open.

| Service | What it is | Listens on |
|---------|------------|------------|
| `cowork-server` | The CoWork server and the web app | `127.0.0.1:5880` |
| `cowork-pool` | The pool: starts a sandbox (rootless podman, under gVisor) for each team agent's thread | Nothing: it connects out to the server |
| `cowork-dex` | Dex, the default sign-in provider. Not there when you gave `install` an `--oidc-authority` | `127.0.0.1:5556`, served under `<url>/dex` |
| `cowork-update.timer` | Runs `cowork-host.sh auto-update` every 5 minutes, after `auto-update on` | Nothing |

| Path | What's in it |
|------|--------------|
| The clone the script is in, e.g. `~/weave-cowork` | The source that gets built. `auto-update` checks out commits here, so don't work in this clone |
| `~/.config/cowork-host/host.env` | The address, and the sign-in provider (Dex's client secret, or your provider's authority, client id and secret) |
| `~/.config/cowork-host/server.env` | The server's settings: data folder, sign-in, voice, the model sign-in. Written by `install`; `voice` and `copilot-sync` add to it |
| `~/.config/cowork-host/runner/` | The pool's token |
| `~/.config/cowork-host/people.tsv`, `dex.yaml` | Dex's sign-ins (only with Dex) |
| `~/.config/cowork-host/copilot-auth.json` | The model sign-in the gateway uses, after `copilot-login` |
| `~/.local/share/cowork-host/data/` | **The data**: `cowork.db` (SQLite), the artifacts' files, `keys/`, the key ring that encrypts the server's secrets (the model provider's key) and signs sign-ins, and `updater.token`, which lets `auto-update` report to the server |
| `~/.local/share/cowork-host/app/`, `runner/` | The running build. `app/.cowork-commit` says which commit it is |
| `~/.local/bin/runsc`, `~/.local/share/gvisor/` | gVisor, which the pool runs sandboxes under (see below) |
| `~/.local/share/cowork-host/app.prev/`, `runner.prev/` | The build before, kept for going back |
| `~/.local/share/cowork-host/backups/` | Database copies made before each update (the newest 10) |
| `~/.local/share/cowork-host/updates.log` | One line for each update, failed update and failed check |
| `~/.config/systemd/user/cowork-*` | The service and timer units |

```sh
deploy/single-host/cowork-host.sh status     # the services, and when the next update check is
```

### Sandboxes run under gVisor

The pool runs each sandbox under [gVisor](https://gvisor.dev) (`runsc`), a kernel in user space between the agent
and the machine's kernel, instead of sharing the machine's kernel the way plain rootless containers do. Agents read
repositories and web pages nobody vouched for, so this is the default. `install` and every update install it for the
service's user without root: `deploy/sandbox/fetch-gvisor.sh` downloads a pinned gVisor release from gVisor's own
bucket, checks it against the SHA-512 pinned in the script, unpacks it into `~/.local/share/gvisor/<release>/` and links
`runsc` into `~/.local/bin`. On a pool machine set up some other way, run that script (or install gVisor as
[gVisor's guide](https://gvisor.dev/docs/user_guide/install/) says); the pool looks for `runsc` on its `PATH`, in
`~/.local/bin`, `/usr/local/bin` and `/usr/bin`.

How a sandbox runs under it, and why:

- `runsc` can't make cgroups under rootless podman, so it runs with `--ignore-cgroups` and the pool starts each sandbox
  in a **systemd user scope** that holds its limits: memory, no swap, tasks, CPU. Look at one with
  `systemctl --user status` (they're described as "Weave CoWork sandbox …"). The pool's user needs a systemd user
  session, which lingering gives it.
- `--network=none` gives the sandbox a loopback only (the runner inside offers the pool's two sockets on it), and
  `--host-uds=open` lets it connect to those two sockets, mounted at `/run/cowork`; nothing else of the machine's is
  mounted.
- The two sockets are in `$XDG_RUNTIME_DIR/cowork-runner/<pool>/<sandbox>/` on the pool's machine (the systemd user
  session sets `XDG_RUNTIME_DIR`), in a folder only the pool's user can open. A socket's path has a length limit (108
  bytes on Linux), so without `XDG_RUNTIME_DIR` they go under the pool's data folder (`COWORK_RUNNER_DATA`), and if that
  path is too long the pool doesn't start: it says so and what to do (`[pool-01] not started: …`).
- The short-lived containers that copy the repository into a thread's volume, and that look at the volume before it's
  deleted, run under gVisor too: both run git on files an agent could have written.

**If `runsc` is missing, the pool doesn't start**, rather than quietly sharing the machine's kernel: `cowork-runner pool
run` (and `pool connect`, before it uses the code) says what's missing and how to install it, and exits.
`deploy/single-host/cowork-host.sh logs pool` shows it. To run sandboxes on the shared kernel on purpose, choose the
runtime: `cowork-runner pool connect … --runtime crun` saves the choice with the pool, and `cowork-runner pool run
--runtime crun` chooses it for one run. `--runtime` also takes a path to an OCI runtime. When the pool connects it tells
the server which runtime it uses, and the server keeps it with the pool.

Starting under gVisor costs little: in the live check (`tests/live/phase9.mjs`) a sandbox's container started in
0.3 to 0.9 s, a small repository's copy into a new volume took 1.6 to 2.6 s (with the pool's first mirror), and the
runner inside connected about a second later. gVisor handles every system call itself, so, as its own documentation
says, work heavy on system calls and files (big builds, large checkouts) runs slower than on the shared kernel.

### On Windows, in WSL2

The script runs unchanged in a WSL2 distribution with systemd on (`[boot] systemd=true` in `/etc/wsl.conf`, the
default for new Ubuntu installs). A few things on the Windows side keep it running:

- **`%UserProfile%\.wslconfig`**: enough memory for builds and sandboxes, and no idle shutdown:
  ```ini
  [wsl2]
  memory=8GB
  vmIdleTimeout=-1
  [general]
  instanceIdleTimeout=-1
  ```
  `wsl --shutdown` applies it, which stops the services until the distribution starts again.
- **A scheduled task at logon** that starts the distribution and keeps it running, for example
  `conhost.exe --headless wsl.exe -d Ubuntu-24.04 --exec /bin/sleep infinity`. Without it, nothing starts after a
  reboot until someone opens WSL.
- **No sleep on AC power**: `powercfg /change standby-timeout-ac 0` and `powercfg /change hibernate-timeout-ac 0`.
- **The HTTPS proxy can run on Windows.** WSL2 forwards `127.0.0.1` ports to Windows, so a proxy on Windows (for
  example `tailscale serve --bg --https=443 http://127.0.0.1:5880`) reaches the server. Check the forwarding from
  PowerShell with `Invoke-WebRequest http://127.0.0.1:5880/api/setup/status`.

## Signing people in

- **With Dex** (the default): `cowork-host.sh person add rosa@lumen.example "Rosa"` prints a password, shown once.
- **With a provider of your own**:
  ```sh
  COWORK_HOST_OIDC_AUTHORITY=https://login.example.ts.net:8443 COWORK_HOST_OIDC_CLIENT_ID=cowork \
  COWORK_HOST_OIDC_CLIENT_SECRET=… deploy/single-host/cowork-host.sh install --url https://cowork.example.ts.net
  ```
  At the provider, the client allows authorization code with PKCE, the redirect `https://cowork.example.ts.net/signin-oidc`,
  and the scopes `openid`, `profile` and `email`. CoWork reads `sub`, `email`, `name` and `preferred_username`, from
  the ID token or the userinfo endpoint. People get their accounts there; `install --dex` goes back to Dex.

Either way, the first person to open CoWork sets the server up and is its admin. Everyone else needs an invite link
from CoWork as well as a sign-in.

## Logs

```sh
deploy/single-host/cowork-host.sh logs server     # the last 80 lines; also: pool, dex, update
journalctl --user -u cowork-server -f              # follow it
journalctl --user -u cowork-update --since today   # what the update checks did
cat ~/.local/share/cowork-host/updates.log         # every update, in one line each
```

If sign-in sends people back to `/?sso=failed`, the server's log says why (`Single sign-on didn't complete`).

## Backup and restore

`auto-update` copies the database before every update into `~/.local/share/cowork-host/backups/` and keeps the newest 10.
For a copy of your own, use SQLite's online backup, which is safe while the server runs:

```sh
python3 -c 'import sqlite3,sys; s=sqlite3.connect(sys.argv[1]); d=sqlite3.connect(sys.argv[2]); s.backup(d); d.close()' \
  ~/.local/share/cowork-host/data/cowork.db ~/cowork-$(date +%F).db
```

A full backup also keeps the artifacts' files in `~/.local/share/cowork-host/data/` and the settings in
`~/.config/cowork-host/` (they hold secrets: keep the copy private). A separate sign-in provider has its own data to
back up.

### The key ring

The secrets the server has to read back, today the model provider's key, are kept in the database encrypted. The keys
that decrypt them are files in `~/.local/share/cowork-host/data/keys/` (`COWORK_KEYS` to put them elsewhere), never in
the database, so a database copy on its own gives no secret away. **Back up the key ring together with the database,
and store the two copies apart**: whoever has both has the secrets.

```sh
tar -C ~/.local/share/cowork-host/data -czf ~/cowork-keys-$(date +%F).tgz keys   # keep it private, away from the database copies
```

The key ring only ever gains keys (a new one every 90 days), so a database copy made at any earlier time still decrypts
with today's key ring. When you restore it, add its files back into `keys/` and keep any that are there: an older key
ring can't read secrets saved after it was copied.

If the key ring is lost, the server still starts. Its log says the model provider's key can't be read, Server settings →
Models says to enter it again, sandboxes' model calls are refused until an admin does, and everyone signs in again.

Database copies made by a build from before 4 December 2026 hold the model provider's key in plain text. The first start
of a newer build encrypts the key in the database and says so in its log; delete the older copies once the new build runs
well, or replace the key at the provider.

To restore a database copy:

```sh
deploy/single-host/cowork-host.sh stop
rm -f ~/.local/share/cowork-host/data/cowork.db-wal ~/.local/share/cowork-host/data/cowork.db-shm
cp ~/.local/share/cowork-host/backups/<copy>.db ~/.local/share/cowork-host/data/cowork.db
deploy/single-host/cowork-host.sh start
```

A backup's name says when it was made and which commit was running then (`20261203T101500Z-3fb90e5.db`). Restore it
with the build of that commit, because a newer build may have migrated the database. Leave `keys/` as it is: it
decrypts older copies too.

## Updates and rolling back

```sh
deploy/single-host/cowork-host.sh auto-update on    # every 5 minutes (off: auto-update off)
deploy/single-host/cowork-host.sh auto-update       # once, now
```

Each run:

1. Fetches `origin/main`. If it's the commit already running, it stops there.
2. Picks the newest of main's last 20 commits, newer than the one running, whose checks passed. Main often moves on
   before its checks finish, so that may not be main's newest commit. Passed means ".NET build and test" and "Web type
   check, test and build" passed (skipped counts, for docs-only changes). It asks GitHub through `gh` when it's signed
   in, otherwise through the public API with no token. It remembers final answers in `checks.cache`, and logs a commit
   that failed its checks once in `updates.log`. If nothing newer has passed, it waits for the next run.
3. Checks the chosen commit out in the clone and builds it, while the running server carries on. If the build fails, the
   running server and its database are left alone, and it logs `<commit> didn't build; still on <commit>`.
4. Stops the server, backs up the database (so the backup holds everything posted until then), starts the new build and
   restarts the pool, and waits up to a minute for `/api/setup/status` to answer.
5. If the server isn't healthy by then, it goes back to the build before and the database as it was when the server
   stopped, and logs `Update failed, still on <commit>`. The key ring stays as it is, and decrypts the database it went
   back to.

A commit that failed to build or to come up isn't tried again; the next commit on main gets a fresh try.

Each run also tells the server what it did, and admins see it under **Updates** in the server menu: how the updater is
set up, how far behind main the server is, each update that started, worked or failed (with the step and the last lines
of its output), the step a running update is on (web app, server and runner, sandbox image, gVisor, then the switch to
the new version: "step 2 of 5", and since when), and a bar across the app while updates fail. It reports with the token the server writes to
`data/updater.token` (readable only by the server's user), to `http://127.0.0.1:5880/api/hosting/updates`. A failure is
reported only after going back, so it lands in the database the server went back to. A report that can't be sent never
stops an update.

`auto-update` runs a copy of the script as it was when the run started, so the update that brings reporting to a host
still runs the old copy and reports nothing; the first reports come from the next run, within 5 minutes. Until then,
Updates says "No updater reports to this server". In the same way, an update's steps show from the update after the one
that brings them.

To go back by hand, to any commit:

```sh
deploy/single-host/cowork-host.sh auto-update off      # or it moves forward again within 5 minutes
git -C ~/weave-cowork checkout --detach <commit>
deploy/single-host/cowork-host.sh rebuild
```

If the newer build had migrated the database, also restore the backup made before it (above). `rebuild` keeps the build
it replaced in `app.prev`.

## Stop, start and uninstall

```sh
deploy/single-host/cowork-host.sh stop        # the server, the pool, Dex and the update timer, until start or a reboot
deploy/single-host/cowork-host.sh start
deploy/single-host/cowork-host.sh uninstall   # removes the services, the timer, the sandboxes and their volumes
```

`uninstall` keeps the data and the settings. To remove everything, after `uninstall`:

```sh
rm -rf ~/.local/share/cowork-host ~/.config/cowork-host
podman rmi cowork-sandbox-opencode:2.4.1
```

Then remove what's outside the script: the HTTPS proxy's rule (e.g. `tailscale serve --https=443 off`), a separate
sign-in provider, and on Windows the scheduled task and the `.wslconfig` settings.
