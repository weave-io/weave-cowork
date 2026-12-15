# Packaged and operated: CoWork as something a company buys and runs

**Status:** prototype · **Contexts:** Hosting, Sandboxing, Identity, Agents · **Updated:** 2026-12-14

**In one line:** the same CoWork build ships as a free self-hosted edition, an Enterprise licence and a hosted service,
installs on one machine, on Kubernetes or air-gapped, grows from one node on SQLite to several on Postgres, backs itself
up, and tells an admin (and an agent the admin trusts) whether it's healthy.

## Why

CoWork runs today as one server on SQLite, installed with `deploy/single-host/cowork-host.sh` or the compose file, and
it follows main. That suits a team trying it out. It doesn't suit a company's IT team, which wants to know before it
says yes: what it costs and who counts as a seat, whether it installs where their code already is (Kubernetes, a
network with no internet), what happens when a machine dies, how to back it up and get it back, what to watch, and how
to stop it changing under a change freeze. The README still says "Experimental … It isn't a product".

## What's true today

- **One node, SQLite.** `src/CoWork.Server/Db.cs` opens one SQLite file (WAL, `busy_timeout` 5 s) and applies 33
  numbered migrations. Realtime is SignalR in the process (`Program.cs`, `AddSignalR`), with no backplane.
- **The event log is the source of truth.** `IEventStore` (`Events.cs`) appends events and can `RebuildProjections()`;
  `Projections.Tables` lists every projection table. The only state no event holds is `events` itself and the tables of
  secrets and sign-ins (`logins`, `runner_secrets`, `invite_codes`), plus the artifacts' files and the key ring outside
  the database. The `LegacyImporter` already rebuilt every view from events and compared them before switching. So a
  move to another database, a backup and a restore drill can all be "copy the events and the secrets, rebuild, compare".
- **Backups exist only in the host script**: `auto-update` copies `cowork.db` before each update and keeps 10
  (`docs/self-hosting.md`). Nothing backs up on a schedule, to another place, or checks a backup can be restored; the
  key ring is backed up by hand.
- **Health:** `/api/setup/status` is what the updater waits for. There's no health route, no metrics, no tracing
  package in `CoWork.Server.csproj`, and no alerts. Admins see a pool offline ("No pool online") and, since #125/#126,
  runner versions and failing updates.
- **Install paths:** single host (systemd user services, Dex, gVisor, Tailscale serve) and `deploy/docker-compose.yml`
  (server, optional LiveKit). Images aren't published (version-and-updates decision 8). No Helm chart, no air-gapped
  bundle. The gateway already speaks OpenAI chat completions and Anthropic messages, so a model on the company's own
  network that speaks either API works in principle.
- **Versions:** commit date and short id, follows main (settled 14 December 2026). No pinned or long-term versions.
- **No editions, no licence, no hosted CoWork.**

## What it could look like

Prototype: [`mockups/cowork/packaged-and-operated.html`](../../mockups/cowork/packaged-and-operated.html), 14 steps with
Play, variants, dark and light, desktop and phone. Screenshots in `docs/screens/ideas/packaged-and-operated/`.

1. **Editions.** Alex compares Free (self-hosted), Enterprise (self-hosted with a licence) and Hosted. People are seats;
   agents are members but never seats. Single sign-on, agents, sandboxes, backups and health are free; Enterprise adds
   more than one node, long-term versions, compliance and support. (Prices are placeholders.)
2. **Install, where.** An install page writes the command and the settings as Alex picks: one machine (today's script),
   Kubernetes (a Helm chart with the server and an in-cluster pool), air-gapped, or compose. Secrets are names of
   Kubernetes secrets, never values.
3. **Air-gapped.** An offline bundle for an internal registry; the gateway points at a model on Lumen Labs' network; the
   licence is a signed file checked offline.
4. **Checks first.** The installer checks the cluster, Postgres, the sign-in provider's redirect (fails, with what to
   do), the gVisor runtime class (a warning: sandboxes would share the node's kernel) and the model, and installs only
   when nothing fails.
5. **Health.** Server → Health: every part (server, database, model gateway, pools, machines, live updates, voice,
   sign-in, connections, backups, disk), each with its numbers, and **agents' work now**: threads working, waiting on a
   person's ask, waiting for a pool, model spend.
6. **Something's wrong.** pool-02 offline, the model provider limiting 12% of requests: a bar for admins, rows that say
   what it means for agents. Rosa (not an admin) sees her thread "waiting for pool-02" as today; Health says it's for
   admins.
7. **fixer looks.** The alert is posted in #ops by the server. Alex asks the **fixer** team agent, which an admin let
   read Health and the server's and pools' logs (no message content, no secrets). It finds the disk full on build-02
   and says the slow replies are the model provider. It can't restart a pool, start a thread afresh, restore or change a
   setting: those stay admins' buttons. The alert clears in #ops.
8. **Alerts.** Nine alerts ship turned on. Each goes to the admins' bar and optionally a channel, email and a webhook.
   OpenTelemetry (OTLP, `/metrics`) carries the numbers out, with no message content.
9. **Backups.** Every night the server backs up what can't be rebuilt (events, sign-in secrets, artifacts) to object
   storage, and the key ring to a separate place. A weekly restore drill rebuilds the backup on the side and checks every
   view matches. Awkward case: the key ring's copy is 41 days old.
10. **Restore.** It says what will be lost (posts, agents' work, secrets saved since) and what happens: every agent
    paused, sandboxes stopped with workspaces kept, a backup of now first, views rebuilt and checked. Only an admin, by
    typing the server's name. No agent can.
11. **Nodes and data.** One node on SQLite; "Move to Postgres" copies and replays with a compare step and a 4-minute
    switch; two nodes, one running the automations. Archiving resolved threads older than 12 months to object storage
    (outcomes and search stay); snapshots for long streams (#general, an agent's never-resolved thread).
12. **Versions.** The updater follows main (built), follows a long-term version (fixes only for 12 months), or is
    pinned, with a security fix still shown.
13. **Licence.** A signed file, checked offline. People who signed in in the last 30 days count; agents and guests
    don't. Over the seats: nothing stops for 30 days. Expired: nothing is deleted, a second node won't start, Enterprise
    extras go read-only.
14. **Hosted.** A public status page with 90 days per part and a 99.9% monthly SLA with credits. A hosted company gets
    its own installation (database, key ring, nodes) in its region; sandboxes on hosted pools or on its own pool, which
    connects out from its network; a full export that a self-hosted CoWork restores.

## How it fits CoWork

- **Hosting grows** from "what this installation runs" to how it runs: nodes, the database, backups and restores,
  health, alerts, the licence. Pools, runners and connections report their health through what they already send.
- **Event model.** Commands *Take backup* (an automation on a schedule, or an admin), *Restore*, *Run restore drill*,
  *Move to Postgres*, *Archive threads*, *Pin version*, *Upload licence*; events `BackupTaken`/`BackupFailed`,
  `RestoreDrillPassed`/`Failed`, `ServerRestored`, `ThreadsArchived`, `UpdaterPinned`, `LicenceInstalled`, and
  `AlertSent` when an alert goes outside CoWork (email, webhook). **Metrics are not events**: they're numbers in
  OpenTelemetry. Health and an alert inside CoWork are views ("notifications are views"); an alert firing or clearing
  is recorded only when someone outside is told. A server-wide *Pause all agents* (projects have one) is what Restore
  uses.
- **Tension: alerts posted by the server.** A post in #ops by "CoWork" has an author that isn't a member. Either the
  server becomes an author kind in Conversation, or alerts stay out of channels (bar, email, webhook only), or an alert
  is a request in admins' inboxes.
- **Tension: restore and running sandboxes.** Restoring rewinds the event log, but sandboxes and personal agents'
  machines keep files written after the restore point. Threads say "restored: replies after 02:00 are gone" and
  agents carry on from their files; nothing tries to rewind a workspace.
- **More than one node** needs: Postgres behind `IEventStore` and Dapper (the SQL is SQLite's today: `json_extract`, `INSERT OR`, `last_insert_rowid`, `PRAGMA` in 28
  files), a SignalR backplane (Redis, or Postgres LISTEN/NOTIFY) with sticky sessions, one node running
  the automations and projections at a time (a lease), and clients that catch up from the log after a reconnect (#95
  did that for one node). Runners and pools reconnect to any node.
- **Hosted, one installation per company**: the same build and image, provisioned by a control plane that is a
  separate product outside CoWork, not a context inside it. No tenant id enters the server. A company's own pool
  connecting out is the pool protocol as it is (the same pattern as CI runners connecting to a hosted control plane).
- **Licence**: checked offline against a public key in the build; it never deletes or locks anyone out. Seats come from
  Identity (people who signed in); agents are listed and free. No vendor's name enters the server.
- **Agents**: a new tool group, `cowork_health` (read-only: Health, alerts, logs without message content or secrets),
  that an admin enables per team agent. Asks don't apply: there's nothing it may ask to do.
- **Unchanged:** Updates and runner versions (#125/#126), the pool protocol, sign-in, the gateway.
- **Not this idea:** compliance (legal hold, retention, export: the enterprise admin session), version and updates
  itself.

## New words

Proposed; none settled until the user agrees.

- **edition**: Free, Enterprise or Hosted. The same build in each.
- **licence**: the signed file that says which edition, for whom, how many people, until when.
- **seat**: a person counted by the licence. Agents are never seats.
- **node**: one server process. "Server" stays the whole installation, however many nodes answer.
- **installation**: one CoWork (its nodes, database, key ring, pools), self-hosted or hosted. Never "tenant".
- **backup** and **restore drill** (a backup rebuilt on the side and compared, without touching the server).
- **health** (a view of every part, admins only) and **alert** (a view an admin reads; sent outside, an event).
- **archive**: resolved threads' events moved to object storage, outcomes and search kept.
- **long-term version**: a version picked every three months that gets only fixes for 12 months. An updater **follows
  main**, **follows a long-term version** or is **pinned**. Never "release channel" (channel is Conversation's word).

## Unknowns

1. **SQLite or Postgres.** (a) SQLite only, with continuous copies (Litestream-style) for backup and a hot spare: one
   node for ever, least work, RTO minutes. (b) **Both, behind `IEventStore`** (recommended): SQLite for one machine,
   Postgres for more than one node; costs a second SQL dialect for 28 files, both databases in CI, and the backplane.
   (c) Postgres only: simplest code later, but every small install needs a Postgres. Recommendation (b), with Postgres
   arriving only with the second node.
2. **Licence model.** (a) Everything open source, pay for hosting and support (Zulip): least friction, least revenue
   control. (b) **One build, a signed licence file unlocks Enterprise** (Mattermost, GitLab EE; recommended): proven,
   works air-gapped, but feature checks in code and two editions to test. (c) Source-available that turns open after
   two years (Sentry's FSL): one edition, but not "open source" to many companies. And in every case: nothing that
   keeps a team safe (sign-in, backups, health) is paid.
3. **Hosted: one installation per company, or one shared.** (a) **One per company** (recommended): the same build,
   isolation by construction, a company can take its backup home; costs a control plane and per-company infrastructure.
   (b) Multi-tenant: cheapest per company, but a tenant id in every query, hub, gateway and pool, a large change to a
   server built as one company. (c) No hosted edition yet. Hosted's own pool option (a company's pool connecting out)
   comes free either way.
4. **Who counts as a seat.** (a) **People who signed in in the last 30 days; agents free** (recommended; Linear,
   Slack, GitLab, Mattermost don't bill bots). (b) Agents counted too: simple, but punishes the thing CoWork is for.
   (c) Usage only (sandbox-hours, tokens): fits hosted pools; hosted can add it on top of (a).
5. **Versions.** (a) Follows main only (today). (b) **Add pinned now, long-term versions with Enterprise**
   (recommended): pinned is cheap (the updater stops); a long-term version needs a fix branch per version, backports and
   CI for each. (c) Numbered releases: reverses the 14 December decision.
6. **Install paths, in order.** Recommended: publish signed images (reopens version-and-updates decision 8), then
   compose with Postgres, then the Helm chart (with the Kubernetes pool, brief 1.6), then the air-gapped bundle.
7. **Health in the app, or only OpenTelemetry.** (a) **Both** (recommended): Health for the admin with no Grafana,
   OTLP and `/metrics` for one who has it. (b) OpenTelemetry only: less to build, nothing for small teams.
8. **Backups.** (a) **Built into the server** (recommended): it knows what's consistent and what can be rebuilt, runs
   drills, reports in Health. (b) Left to the host (today's script, pg_dump, Litestream): no drills, nothing in the app.
9. **Agents and operations.** (a) No agent reads operations. (b) **A read-only `cowork_health` tool an admin enables
   per team agent** (recommended). (c) Agents that may also restart pools or start threads afresh: no, those stay
   people's.
10. **Alerts in channels.** (a) **A server-authored post in a channel an admin picks** (recommended, needs the server
    as an author kind in Conversation), (b) only the bar, email and webhook, (c) a request in each admin's inbox.

## What it would take

Thin slices, in order, each with its demo sentence:

1. **Health and OpenTelemetry** (Hosting, Sandboxing): "Alex opens Health and sees pool-02 offline and the model
   provider limiting requests, and the same numbers in Grafana."
2. **Alerts** (Hosting, Conversation): "pool-02 is offline for 5 minutes; Alex's on-call webhook fires and #ops gets a
   post, which clears when it's back."
3. **Backups and restore drills** (Hosting): "Every night the server backs up to object storage; on Sunday a drill
   rebuilds it on the side and Health says it matched."
4. **Restore from the app** (Hosting, Agents): "Alex restores last night's backup; every agent pauses, threads say what
   was lost, and agents carry on from their files."
5. **`cowork_health` for team agents** (Agents): "Alex asks fixer why replies are slow and it reads Health, not
   messages."
6. **Published images and Postgres behind the event store** (Hosting): "The same image runs on SQLite or Postgres; a
   SQLite server moves to Postgres by copy, replay and compare."
7. **A second node** (Hosting, Conversation, Runners): "Stop cowork-0; people stay connected through cowork-1 and
   runners reconnect within seconds."
8. **The Helm chart** (Hosting, Sandboxing with brief 1.6): "`helm install` brings up two nodes and a pool that makes a
   pod per thread."
9. **Pinned and long-term versions** (Hosting): "Alex pins the server for a change freeze; a security fix still shows."
10. **Licence and editions** (Hosting, Identity): "A licence file lets a second node join; without one it refuses and
    says why."
11. **The air-gapped bundle** (Hosting): "The bundle installs with no internet, against a model on Lumen Labs' network."
12. **Archive and snapshots** (Hosting, Conversation): "Threads resolved over a year ago move to object storage and
    still turn up in search."
13. **Hosted CoWork** (a control plane outside the server): "Lumen Labs signs up and gets its own installation in
    eu-west, with its own pool connecting from its network."

The architecture change (a Hosting context that grows, the control plane as a separate system, the backplane and the
Postgres event store) becomes a planned change in `docs/architecture/model/proposals/` once the user picks a direction.

## Where it came from

- The whole-product map (`mockups/cowork/whole-product.html`, area "Packaged and operated"), from the session "The
  Future", 14 December 2026.
- Research with sources: [`research.md`](research.md) (Mattermost, GitLab, Zulip, Sentry, GitHub Enterprise Server,
  SignalR scale-out, SQLite replication, backups, OpenTelemetry in ASP.NET Core, release support windows, hosted
  offerings and SLAs, hybrid runners).
- Related: [version and updates](../version-and-updates/README.md), [thousands of threads](../thousands-of-threads/README.md),
  [pools for every cloud](../pools-for-every-cloud/README.md), `docs/self-hosting.md`, `mockups/cowork/self-hosting.html`.

## History

- 2026-12-14 · prototype · written down with a 14-step prototype, research and unknowns, from the whole-product map
