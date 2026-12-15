# Enterprise admin and compliance: what a company's IT and security team needs before saying yes

**Status:** prototype · **Contexts:** Identity, Agents, Connections, Hosting, and a new Compliance context (proposed) · **Updated:** 2026-12-14

**In one line:** people and groups from the company's directory, roles and channel permissions, an audit that covers
what agents did outside CoWork and streams to a SIEM, retention and legal holds, eDiscovery exports that include
agents' harness sessions, data loss prevention on posts *and* on agent output, and your own key.

Prototype: [`mockups/cowork/enterprise-admin.html`](../../mockups/cowork/enterprise-admin.html) (a 14-step walkthrough,
and free clicking; switch between Alex the admin, Priya the compliance officer and Rosa). Screenshots:
[`docs/screens/ideas/enterprise-admin/`](../../docs/screens/ideas/enterprise-admin/).

## Why

A company's security team asks the same questions of every chat tool: who gets in and who gets thrown out, who may do
what, where's the audit and can we stream it, how long is data kept, can we hold it for a lawsuit and export it, does
anything stop secrets leaking, whose keys. Slack Enterprise+, Teams with Purview and Mattermost Enterprise answer them;
Zulip answers SAML, SCIM and export even in its free self-hosted edition. CoWork today answers only the first one.

CoWork has a harder version of the problem, because **agents are members**. They run shell commands, push to
repositories and write to the issue tracker for someone. Slack doesn't audit individual agent actions in its code
channels and adds no rule on who may prompt an agent; Purview covers Copilot agents' prompts and responses but not
Copilot memory; GitHub's agent control plane records `actor_is_agent` and who an agent acted for, and keeps 180 days.
CoWork already knows, for every agent action, who asked, who allowed it, where it ran and through which connection.
That's the thing to sell to a security team, and today an admin can't get it out.

### What exists today (from the code, 14 Dec 2026)

- **Sign-in:** plain standard OIDC with three settings (`Sso.cs`); a person is issuer + subject; no passwords; no
  tokens kept from the provider (`SaveTokens = false`), so CoWork can't notice someone was turned off at the provider.
- **Roles:** a person is `admin` or not (`Api.People.cs`, `Access.IsAdmin`); projects have lead and contributor
  (`Access.ProjectRole`). Channel visibility is one SQL rule (`Access.SeesChannel`): added people, the project's
  members, admins. No groups, no custom roles, no per-channel permissions beyond private.
- **Removing a person** (`DELETE /people/{id}`) appends `PersonRemoved` and **removes all their personal agents**
  (`RemoveAgent` for each), which ends those agents' threads.
- **Audit:** `AuditProjection.cs` turns events into one sentence each, with tool calls, asks and answers folded into
  one sentence ("Rosa asked reviewer (Alex's agent) to run `git log -3`. Alex allowed it once. It ran on build-01.").
  Message text is never in it. Admins only (`GET /audit`), shown in a dialog with three filters (`Audit.vue`). No
  export, no stream, no structured fields in the API, no retention of its own.
- **Outside calls are not in the audit.** The tool gateway records `OutsideToolCalled` (agent, on whose behalf, task,
  connection, tool, teams, level, outcome; never its arguments, `Connections/ToolGateway.cs`), but `AuditProjection`
  has no case for it: it shows only as a row in the thread.
- **Deleting and redacting:** delete hides a post in the views and keeps the event; **redact rewrites the events in
  place** (`Redaction.RewriteEvents` sets `body` to `[redacted]` in `MessagePosted`, `MessageDelivered`,
  `AgentReplied`). So a legal hold today couldn't keep a redacted post: the original is gone.
- **Retention:** only the sandbox volume of a done thread (`SandboxRetentionSet`, 5 s to a year). Events are kept
  forever.
- **Keys:** server secrets are encrypted with an ASP.NET Data Protection key ring kept as files outside the database
  (`ServerSecrets.cs`, `KeyRing`); tokens and codes are stored as hashes. No key provider, no per-stream keys.
- Not built: SCIM, groups, custom roles, session policies, legal hold, eDiscovery, DLP, analytics, approvals of
  harnesses or packages.

## What it could look like

The prototype's walkthrough, as Lumen Labs would use it:

1. **Overview.** Alex opens Admin (a shield in the rail). A page answers the security team's questions one by one,
   each a link to where it's set, with a tick or what's missing.
2. **People from the directory.** The company's directory pushes people and groups over SCIM 2.0. A group maps to
   something in CoWork: Checkout team → contributor in Checkout app and "may enrol personal agents"; Legal →
   compliance officer; Admins → admin. A blocked group (Contractors) can't sign in. Matching is by issuer + subject,
   never email.
3. **A leaver.** The directory turns Sam off. CoWork signs Sam out of every sign-in, **suspends** sam-fixer (its
   runner's token stops working, its threads stop), and its ask that was waiting for Sam now waits for Rosa, the
   project's lead. Sam's posts and sam-fixer's harness sessions are kept as retention says.
4. **A compliance officer.** Priya gets a role that sees the audit, places holds, runs exports and reviews DLP, but
   doesn't read channels she isn't in. Each permission has a People and an Agents column; for these the Agents column
   says "never".
5. **Channel permissions, Discord's way.** In #checkout-alerts: @everyone reads, leads and the `ci` agent post, every
   other agent may read but not post or start threads. Deny/inherit/allow per channel, applied in Discord's order
   (@everyone, then roles, then single members; a later allow beats an earlier deny).
6. **Approvals.** Rosa wants a personal agent on Codex, which isn't an approved harness. Her runner can't enrol until
   Alex allows it, for her or for everyone. Connection kinds and canvas packages are approved the same way.
7. **The audit, with outside calls.** "Rosa asked fixer to comment on LUM-142 in the issue tracker, through Lumen
   tracker. Rosa allowed it once. It was done." Click a sentence for its fields: event and position, stream, agent,
   on behalf of, allowed by, connection, tool and level, resource, thread, outcome; "arguments: not recorded".
8. **A SIEM stream.** JSON lines (OCSF-shaped) over HTTPS, or syslog. When the collector answers 401, the page says
   so, keeps every entry, and catches up in order once the token is fixed.
9. **A legal hold** on #checkout-app, Sam and sam-fixer from 1 November. It keeps posts (deleted and redacted ones
   too), threads, agents' harness sessions, tool calls and asks, outside calls, artifacts and canvas versions, and
   sandbox volumes, past their retention and past anyone deleting them. People on hold aren't told unless the
   officer turns that on.
10. **eDiscovery.** Priya searches the case (who, where, when, words) and exports posts as EML, each harness session as
    JSON lines, an index of who asked for each agent action, and a manifest of hashes. Alex, an admin, can't run a
    case: changing the audit and reading what's held are kept apart.
11. **Data loss prevention on agent output.** fixer's answer contains what looks like a merchant key. The line is held
    back; Rosa, who started the thread (who answers for a team agent), gets an ask: "Post with that line hidden" or
    "Don't post it". Everyone else sees "fixer is waiting for Rosa". The same rules check outside calls at the tool
    gateway and pushes at the git proxy.
12. **Your own key, and every place data goes.** The key ring's keys are wrapped by a key in Lumen Labs' own key
    provider, a separate process speaking a key protocol (like a pool), so no cloud's key service is named in CoWork.
    The page lists every place data goes: the server, sandboxes on pool-01, personal agents' laptops, the model
    provider, the connections, with the ones outside the company in amber.
13. **Analytics.** People active, threads with agents, asks answered and refused, by group. Costs stay in mission
    control.
14. **Without access.** Rosa opens Admin and sees who the admins are and a button to message them.

## How it fits CoWork

- **Identity** gains the directory (SCIM endpoint, its token stored as a hash), groups, group mappings, custom roles,
  sign-in policies and a periodic check with the sign-in provider. `Access` stays the one place that decides; it gets
  roles and channel permissions instead of `role='admin'` and `SeesChannel` alone. Server roles stop being "admin or
  none" (AGENTS.md says that today: a settled word changes, so the user decides).
- **Agents** gains *suspended* (a leaver's personal agent), approved harnesses, and "who answers" falling back to a
  lead when the owner is gone. An agent can never hold a server role.
- **Connections:** the tool gateway and the git proxy check DLP rules on the way out, as they already check access.
  `OutsideToolCalled` goes into the audit.
- **A new Compliance context (proposed)** owns the audit's export and stream, retention policies, legal holds, cases
  and exports, and DLP rules. It reads other contexts' events (all of them, by design, like the audit projection does
  today) and produces its own: `LegalHoldPlaced`, `RetentionApplied`, `CaseExported`, `OutputHeld`. The audit
  projection could move into it.
- **Hosting** gains the key provider (a key protocol in `CoWork.Contracts`, a process that connects out, like a pool);
  no cloud's KMS in the server, as for pools and sign-in. Where a hosted CoWork runs (data residency as a region)
  belongs to the packaged-and-operated area.
- **The big architectural change is deleting from an event store.** Retention needs events to go away; a hold needs
  them to stay even when someone redacts. The prototype assumes **a key per stream ("crypto-shredding")**: events are
  encrypted with their stream's key; retention destroys the key, the events stay unreadable, views rebuild without
  them; redaction becomes "destroy this post's key" instead of rewriting events; a hold keeps the key. The same
  per-stream keys give Slack-style revocation per channel and month with your own key provider. This needs its own
  planned change in `docs/architecture/model/proposals/` before anything is built.

## New words

All proposed; none is settled until the user agrees.

- **directory:** the company's own list of people and groups that pushes to CoWork over SCIM (Identity).
- **group:** a set of people from the directory; mapped to roles and projects, never edited in CoWork (Identity).
- **role** (server role): a named set of permissions, built in (admin, compliance officer) or custom. Changes the
  settled "server roles: admin or none".
- **compliance officer:** the built-in role that sees the audit, holds, exports and DLP, without reading channels.
- **leaver:** a person the directory turned off. **suspended:** a leaver's personal agent: kept, can't run.
- **channel permission:** deny / inherit / allow of read, post, start threads, for @everyone, a role or one member.
- **retention policy**, **legal hold** (a hold), **case**, **export** (Compliance).
- **audit stream:** the audit sent, entry by entry, to the company's SIEM.
- **data rule:** one data loss prevention rule; **held back:** what DLP stopped until whoever answers decides.
- **key provider:** the process that holds the key that wraps CoWork's key ring (Hosting).

## Unknowns

1. **A leaver's personal agents.** (A) Suspend them, hand their threads and waiting asks to a project lead, keep
   everything as retention says (recommended; a little new state in Agents). (B) Remove them, as today: simplest, but
   a lawsuit loses the agent as a custodian and open threads just stop. (C) Transfer ownership to the leaver's
   manager: needs a manager from the directory, and the new owner inherits an agent they never set up.
2. **How rich roles get.** (A) Built-in roles (admin, compliance officer, lead, contributor, guest) plus custom roles
   from a fixed list of permissions, and per-channel deny/inherit/allow of read, post and start threads (recommended:
   Discord's model, which people know, in a small surface). (B) Built-in roles only: cheapest, and the first company
   that wants "read-only auditor in one project" can't. (C) Attribute-based rules: powerful, hard to explain, hard to
   audit.
3. **Who may read held content.** (A) Only compliance officers, and an admin can't run a case unless also one
   (recommended; separation of duties, as Slack's Legal Holds Admin and Purview's eDiscovery roles do). (B) Admins can
   do everything: simpler for a small company, fails most security reviews.
4. **Deleting from the event store.** (A) A key per stream and crypto-shredding (recommended: keeps the log
   append-only, makes redaction honest, gives per-channel revocation with your own key; costs a refactor of the event
   store and projections, and a migration that encrypts existing events). (B) Rewrite the log: tombstone events and
   compaction, like redaction does today; simpler now, but the log stops being a record, and backups still hold the
   old data. (C) Keep everything forever and only hide: fails every retention requirement.
5. **What counts as a record.** (A) Posts, threads, harness sessions turn by turn, tool calls and asks, outside calls
   (metadata), artifacts and canvas versions, sandbox volumes (recommended). (B) Posts and threads only, like most chat
   tools: cheaper exports, but misses exactly what makes CoWork different. Related: outside calls' arguments are never
   recorded today; a company may need them for writes (the comment text Rosa allowed). Recommendation: keep writes'
   arguments, encrypted under the thread's stream key, so retention and holds treat them like posts.
6. **DLP on an agent's answer.** (A) Hold it back and ask whoever answers for the agent (recommended: the same ask
   model as everything else). (B) Redact silently: nobody waits, but the agent and the person don't know why. (C)
   Block the whole answer. For outside calls and pushes the default is block, with "ask" per rule.
7. **Telling people they're on hold.** (A) Not by default, the officer may turn it on (recommended; Mattermost and Slack
   don't tell). (B) Always tell.
8. **Your own key.** (A) A key protocol and a separate key provider process, like pools (recommended; no cloud named in
   CoWork; one provider to write per KMS). (B) Built-in support for two or three cloud KMSs: faster to the first
   customer, breaks the extension-point rule.
9. **The audit stream's shape.** (A) JSON lines shaped like OCSF over HTTPS, plus syslog (recommended). (B) CEF. (C)
   Only a pull API. The audit's own retention (2 years, as Slack) and a hash chain per day are recommended either way.
10. **Personal agents' machines.** They hold workspaces outside anything the company runs. Options: (A) say so on the
    "where data goes" page and let admins limit who may enrol runners (recommended for now); (B) require team agents
    only for some projects; (C) a runner that encrypts its workspaces with a key from the server.

**What changes for existing data:** existing people stay; a directory takes over only people it matches by issuer +
subject. Existing events would need encrypting under per-stream keys (if 4A). Past redactions can't be undone. The
audit gains entries for past `OutsideToolCalled` events on its next rebuild.

## What it would take (thin slices, in order)

1. **An audit a security team can take away.** `OutsideToolCalled` in the audit, structured
   fields in the API, CSV and JSON lines export, the SIEM stream with catch-up. *Demo: Priya streams the audit and
   finds every write fixer made in the issue tracker for Rosa.* (Identity, Connections, audit projection.)
2. **The compliance officer role.** The first role beyond admin, with separation from admin. *Demo: Priya sees the
   audit and Alex can't run a case.* (Identity.)
3. **The directory and leavers.** SCIM 2.0 users and groups, group mappings, periodic check with the sign-in provider,
   suspended personal agents and asks falling back to a lead. *Demo: Sam leaves in the directory; within a minute Sam
   is signed out, sam-fixer is suspended and its ask waits for Rosa.* (Identity, Agents.)
4. **Per-stream keys** (a refactor PR with its own planned change, if 4A). *Demo: a redacted post's original is
   unreadable in the database, and every view rebuilds the same.* (Conversation's events, every projection.)
5. **Retention and legal holds.** *Demo: #watercooler's posts older than 90 days are gone at 02:00, except those Priya
   put on hold.* (Compliance.)
6. **eDiscovery cases and exports**, harness sessions included. *Demo: Priya exports the Checkout incident with
   sam-fixer's session and who asked for each action.* (Compliance.)
7. **Data loss prevention** on posts, agent answers, the tool gateway and the git proxy. *Demo: fixer's key is held
   back and Rosa chooses to post it hidden.* (Compliance, Conversation, Connections.)
8. **Custom roles and channel permissions.** *Demo: in #checkout-alerts only leads and ci post.* (Identity,
   Conversation.)
9. **Your own key provider.** *Demo: Lumen Keys turns the key off and CoWork stops reading.* (Hosting.)
10. **Approvals, session policies, analytics.** (Agents, Identity.)

## Where it came from

- The whole-product map (`mockups/cowork/whole-product.html`, area `admin`) and the landscape research
  (`ideas/sources/collaboration-landscape.md`, section 13), session "The Future", 14 Dec 2026.
- Discord's permission order: <https://docs.discord.com/developers/topics/permissions>
- Slack: audit logs <https://slack.com/help/articles/360000394286-Audit-logs-on-Enterprise-Grid>, SCIM
  <https://docs.slack.dev/admins/scim-api/> (bot users can't be deactivated over SCIM), Enterprise Key Management and
  its per-channel, per-hour data keys <https://slack.com/intl/en-in/enterprise-key-management> and the EKM
  implementation guide.
- Microsoft Purview for Copilot Studio agents (audit, retention, eDiscovery; memory not covered):
  <https://learn.microsoft.com/en-us/purview/ai-copilot-studio>,
  <https://edrm.net/2026/10/ransomware-logs-and-copilot-memory-put-ai-agent-records-on-the-ediscovery-agenda/>
- GitHub's agent control plane (`actor_is_agent`, on-behalf-of, 180 days, SIEM streaming):
  <https://github.blog/changelog/2026-02-26-enterprise-ai-controls-agent-control-plane-now-generally-available/>
- Mattermost retention, legal hold (silent, a plugin) and compliance export:
  <https://docs.mattermost.com/administration-guide/comply/data-retention-policy.html>,
  <https://docs.mattermost.com/administration-guide/comply/legal-hold>
- Zulip SCIM and compliance export in the free self-hosted edition: <https://zulip.com/help/scim>
- EnterpriseReady's RBAC ladder: <https://www.enterpriseready.io/features/role-based-access-control/>

Not this idea: installing, high availability and editions (the packaged-and-operated area), cost views (mission
control), guests and shared channels (working with other organisations), connection packages and harness sign-in
(their own proposals).

## History

- 2026-12-14 · prototype · researched, prototyped and written up, from the session "The Future"
