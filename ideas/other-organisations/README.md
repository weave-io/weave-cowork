# Working with other organisations: guests, shared channels between servers, and enquiries from customers

**Status:** prototype · **Contexts:** Identity, Conversation, Agents, a new Partners context · **Updated:** 2026-12-14

**In one line:** Lumen Labs can let a contractor in as a guest, share a channel with a partner company's own CoWork
server, and turn a customer's email into work. An agent never starts on an outsider's word without a yes from whoever
answers for it.

## Why

Today CoWork only knows people inside one company. Facts from the code:

- **Everyone who joins is a full member.** An invite link (`POST /api/invites/{code}/accept` in `Api.Auth.cs`) records
  `PersonJoined` with `role = "member"`. There is no other kind of person.
- **Every person sees every public channel outside a project**, and every public channel of a project they're in
  (`Access.SeesChannel` in `Access.cs`). A contractor added to one channel would see `#general` and every other
  server-wide channel too.
- **Who may give an agent work** is the grant per project, "owner" or "members" (`Dispatcher.Refusal`), and for a team
  agent whoever starts the thread answers its asks. A contractor who is a project member would answer a team agent's
  asks in their own threads.
- **Nothing crosses to another server.** One SQLite database, one OIDC sign-in provider (`COWORK_OIDC__*`), no
  server-to-server protocol. Partners can only be invited in as people.
- **There's no way in for someone without an account.** A customer's email or a form has nowhere to land.

Slack (Connect, guests), Teams (shared channels) and Linear (Asks, customer requests) all do this; none of them was
built for agents. Slack adds no rule of its own about who may prompt an agent in a Slack Connect channel; vendors turn
their agents off there by default instead (see "Where it came from"). CoWork's angle: self-hosted servers federate
instead of sharing one cloud, and **who answers approves** carries across company lines.

## What it could look like

The prototype is [`mockups/cowork/other-organisations.html`](../../mockups/cowork/other-organisations.html): ten steps
with Play, and free clicking; "Seen by" switches between the people on each side.

1. **A guest.** Rosa, lead of Checkout app, invites Jonas Berg (Fernhill Studio) as a guest: #checkout-design only,
   until 31 Jan 2027, and she answers for him (his **sponsor**). She gets a one-time link.
2. **What a guest sees.** Jonas sees only #checkout-design, a bar saying he's a guest and who answers for him. Everyone
   else sees a `GUEST` chip and "Fernhill Studio" on his posts, and a Guests group in the member list.
3. **A guest's mention.** Jonas writes "@reviewer check the sheet's colours". reviewer doesn't start. Jonas gets a
   private line ("a guest's mention needs a yes from whoever answers for you; Rosa Diaz has been asked"), and Rosa gets
   a request: **Let reviewer start**, **Always for Jonas and reviewer**, or **Not now**.
4. **Who answers.** reviewer works in Jonas's thread, but its ask (reach a host off the network list) goes to Rosa.
   Jonas sees "reviewer is waiting for Rosa Diaz".
5. **Link a partner.** Alex (admin) links Lumen Labs' CoWork with Keelson Pay's: a one-time code to their admin, then
   four words from each server's key, read out on a call. Partners is a list in Server settings.
6. **Share a channel.** Rosa shares #checkout-partners with Keelson Pay, choosing: their people post or only read;
   files; agents' tool calls as one line or in full; what their mentions of our agents do; history from now or all.
   Mei, Keelson's lead, accepts on their server.
7. **One channel, two servers.** The same posts on both servers; each sidebar has a "Shared with other organisations"
   group; people and agents from the other side carry their organisation's badge and name. "Who keeps what": each
   server keeps its own copy, signed by the server each post came from.
8. **Agents across the line.** Tomás (Keelson) mentions reviewer: a request to Rosa. reviewer asks to read
   #checkout-app (Lumen only) for the shared thread, because what it learns could reach Keelson: Rosa answers. Rosa
   mentions settler, Keelson's agent: the request goes to Mei on Keelson's server, Rosa sees "Mei Tanaka answers for
   it there". The three-turn loop limit counts across both servers.
9. **A customer writes in.** Dana Wu (Oakbridge Grocers) emails checkout-help@lumen.example. It becomes an
   **enquiry**: a thread in #checkout-intake. triager (a team agent) finds two other customers with the same problem
   and suggests joining it to Sam's thread; Sam decides. triager's drafted reply is an ask: Sam sends it, as Sam.
10. **When it goes wrong.** A guest's access ends; the partner's server is offline (keep posting; it arrives later);
    the partner stops sharing (both keep what was posted until then); a partner's agent tries to read a channel that
    isn't shared (refused); a sponsor leaves (requests go to the project's leads, and Alex is asked to answer for Jonas
    or end his access); two organisations' agents loop; the form is spammed; an empty intake channel.

## How it fits CoWork

- **Identity: guests.** A person gets a kind, member or guest, stored with `PersonJoined` (stored names stay: an old
  `role = "member"` reads as a member). A guest invite carries the channels and projects, the end date and the sponsor;
  joining with it records `GuestJoined`-style facts and channel memberships. `Access.SeesChannel` gains one rule: a
  guest sees only what they were let into, never server-wide public channels; search, the people list and
  `cowork_read_channel` follow `SeesChannel`, so they follow too.
- **Agents: who answers for a guest.** A mention by a guest is never taken straight away: `Dispatcher.Post` already
  turns a mention that can't be taken into a private line and a request (`Refusals.cs`, #63); a guest's mention is one
  more reason, whose fixer is the sponsor. Once it's yes, whoever answers for the team agent in that thread is the
  sponsor, not the guest. This fits the agreed **task** state machine (offered → accepted / refused): a guest's
  mention is a task offered and held for a yes.
- **A new context, Partners.** It owns the link to another CoWork server (its address, its key, its state), which
  channels are shared with it and on what rules, and the server-to-server protocol. It translates at the boundary: a
  post from Keelson becomes a command in Conversation's words (a post by a remote member), and a remote member is a
  member whose home is another server. Conversation never learns about servers. Sketch of the contract: each server has
  its own signing key; a shared channel's posts, replies, edits and deletions travel as signed events; the server that
  owns the channel orders them and is the authority on who's in it (Slack Connect's ownership, without Matrix's
  conflict resolution). Whoever can reach the other connects out, as pools and canvas services do.
- **What never crosses:** asks (they stay with whoever answers, on the agent's home server), harness sessions, tool
  calls in full unless the channel says so, canvases (a link that opens on the owning server), and anything from a
  channel that isn't shared. An agent in a thread of a shared channel reads other channels only with a yes (an ask),
  since what it reads may end up in what it posts.
- **Intake.** An **enquiry** is a thread in an intake channel whose root post's author is a **contact** (someone outside
  CoWork, not a member). Sources come in as commands in CoWork's words: a form CoWork serves, a mailbox it reads, or
  "Make an enquiry" on a post in a shared channel. Replying to a contact is an outside message, so it is recorded as an
  event and is always a person's act (an agent drafts; sending is an ask). Where an accepted enquiry goes next (a task,
  a project's work tracker) is for the work tracker's own design.
- **Architecture:** this adds a context (Partners), a contract between servers, a new kind of person (Identity) and
  contacts (Conversation). Once a direction is agreed it is drawn as a planned change in
  `docs/architecture/model/proposals/` with its flows (link a partner, share a channel, a remote mention).
- **Not here:** SCIM, groups and roles (the enterprise admin prototype); the work tracker; connection packages and
  Linear (Connections) are a different thing: those are outside services CoWork acts on, these are other organisations'
  people and agents.

## New words

Proposed; none is settled until the user agrees.

- **guest** (Identity): a person who signs in but sees only the channels and projects they were let into, until an end
  date. Marked `GUEST` with their own organisation's name.
- **sponsor** (Identity, read by Agents): the person who answers for a guest: their mentions of agents come to the
  sponsor as requests, and the sponsor answers agents' asks in the guest's threads.
- **partner** (Partners): another organisation's CoWork server linked with this one. Not "connection" (that's an
  outside service's account) and not "federation" on screens.
- **shared channel** (Partners, Conversation): a channel two or more partners each hold a copy of; one of them owns it.
- **remote member** (Partners): a person or agent whose home is a partner's server.
- **enquiry** (Conversation): something an outsider sent in, as a thread in an intake channel. Not "request" (a
  person's one-button to-do) and not "ask" (an agent's permission request).
- **contact** (Conversation): someone outside CoWork who sent an enquiry; never a member.
- **intake channel** (Conversation): a channel enquiries arrive in, with its sources (form, email, shared channels).

## Unknowns

1. **How guests sign in.** CoWork has one OIDC provider, and Jonas isn't in Lumen's.
   - A. The company's provider admits outside accounts (most can: guest or external users). Nothing to build in
     CoWork; the admin does it in their provider. Cost: none in CoWork; some providers charge per external user.
   - B. A second OIDC provider for guests only (any standard provider), picked on the sign-in page. Cost: a provider
     list in settings, a choice on the sign-in screen, issuer checks per provider. Still no passwords.
   - C. Guests only through a partner's server (no guest accounts at all). Cost: contractors without a CoWork can't
     join.
   - **Recommendation: A first, B when someone needs it.** Keeps sign-in plain OIDC with no vendor named.
2. **Who may invite a guest.** A. Admins only (Slack's default). B. Leads, for their project's channels, and admins.
   C. Anyone, with an admin's approval. **Recommendation: B**: a lead already decides who's in a project; admins see
   every guest in Server settings › People.
3. **What a guest's mention may start.** A. Nothing without a request to the sponsor, each time, with "Always for
   Jonas and this agent" as a standing yes (prototype). B. Never: guests can't mention agents. C. Like any member.
   **Recommendation: A.** It is the same pattern as #63's requests, and the user's rule that an agent must not run on
   a guest's word.
4. **Guests' own agents.** A. A guest can't have a personal agent here. B. They can, owned by them and answered by
   their sponsor. **Recommendation: A** for now; a contractor's agent comes through a partner instead.
5. **How servers share a channel.**
   - A. CoWork's own protocol: signed events, the owning server is the authority and orders posts; a copy on each
     side. Cost: a new contract and its check suite; weeks, not months. Only CoWork servers can join.
   - B. Matrix's server-to-server protocol (rooms as an event graph, state resolution, server ACLs). Cost: months, and
     CoWork's threads, agents and asks would need custom event types anyway; gain: Element and other Matrix servers
     could join.
   - C. No federation: partners only as guests on our server. Cost: none; but the partner's agents and policies can't
     come along.
   - **Recommendation: A**, with Matrix's good ideas (origin-signed events, keys checked out of band, an ACL per
     channel) and Slack Connect's ownership (only the owner adds organisations or stops sharing).
6. **When a partner leaves.** A. Each keeps its copy up to then (Slack, Matrix; prototype). B. The channel is deleted on
   both (Mattermost since 10.10). **Recommendation: A**, each server's retention and legal hold then apply to its own
   copy.
7. **Their mentions of our agents.** A. A request to whoever answers for the agent (prototype). B. A per-channel
   standing yes ("Keelson may give reviewer work"). C. Never. **Recommendation: A by default, B as a choice in the
   channel's sharing rules**, since a busy shared channel would otherwise flood a lead with requests.
8. **What an agent in a shared thread may read.** A. Only the shared channel, more with an ask (prototype). B. All it
   normally sees. **Recommendation: A**: otherwise an agent can carry internal channels to a partner without anyone
   choosing to.
9. **Agents' tool calls in a shared channel.** A. One line ("reviewer ran 4 tools · 22 s"), the default (prototype).
   B. In full. C. Nothing. **Recommendation: A** by default, B per channel.
10. **Where enquiries come from, in order.** A. A form CoWork serves (no new infrastructure; needs spam control).
    B. An email address (CoWork reads a mailbox over IMAP, and sends replies over SMTP: neither exists today).
    C. "Make an enquiry" on a post in a shared channel. **Recommendation: C, then A, then B**: C needs nothing new
    outside CoWork.
11. **What an agent may do with an enquiry.** A. Suggest (duplicates, project, urgency) and draft replies; a person
    joins, accepts, declines and sends (prototype). B. Also accept and reply on its own for known questions.
    **Recommendation: A** first.
12. **Vocabulary:** the eight words above, especially **enquiry** (vs "ticket" or "customer request", which clashes with
    request) and **partner** (vs "connected server"). **Recommendation:** as proposed.

**What changes for existing data:** nothing is rewritten. Everyone who has joined stays a member; a stored
`role = "member"` reads as a member. Existing channels aren't shared until someone shares them.

## What it would take

Thin slices, in order, each with its demo sentence:

1. **Guests** (Identity, Conversation, Agents). "Rosa invites Jonas to #checkout-design until 31 January; he sees only
   that channel, marked as a guest, and his mention of reviewer becomes a request to Rosa, who then answers reviewer's
   asks in his thread."
2. **Guest upkeep** (Identity). "Jonas and Rosa are told five days before his access ends; Rosa extends it; when Rosa
   leaves, Alex is asked to answer for Jonas or end his access."
3. **Enquiries from a shared channel and a form** (Conversation, Agents). "Dana's form lands as an enquiry in
   #checkout-intake; triager suggests joining it to Sam's thread; Sam does, and sends triager's draft."
4. **Enquiries by email** (Conversation, Hosting for the mailbox). "An email to checkout-help@ is an enquiry; Sam's
   reply arrives in Dana's mailbox."
5. **Partners: link two servers** (Partners). "Alex and Mei link Lumen Labs and Keelson Pay, checking four words each."
6. **Partners: a shared channel** (Partners, Conversation). "Rosa shares #checkout-partners; Mei and Rosa post in it
   from their own servers, each sees the other's organisation, and each keeps a copy."
7. **Partners: agents across the line** (Partners, Agents). "Tomás's mention of reviewer becomes Rosa's request;
   Rosa's mention of settler becomes Mei's; asks stay home; reviewer asks before reading #checkout-app."
8. **Partners: offline and leaving** (Partners). "Keelson's server goes away and comes back with nothing lost; Keelson
   leaves and both keep what was posted until then."

## Where it came from

- The user's brief for the whole product, 14 December 2026 ("the best of Slack, Discord, GitHub and Linear …
  professionally packaged enterprise service"), and the session "The Future"'s map (`mockups/cowork/whole-product.html`,
  area `external`).
- [`ideas/sources/collaboration-landscape.md`](../sources/), section 12 "External collaboration", and the Slack,
  Teams and Linear notes there.
- Slack guests: single- and multi-channel guests, admins invite, members request, a square or triangle badge, an end
  date with a reminder 5 days before, guests can't use AI features.
  https://slack.com/help/articles/202518103-Multi-Channel-and-Single-Channel-Guests
- Slack Connect: up to 250 organisations per channel; only the owning organisation invites or removes organisations
  and sets posting permissions; each decides what profile details outsiders see; external people carry their
  organisation's icon; apps added by another organisation show that organisation's icon.
  https://slack.com/help/articles/115004151203
- Agents in Slack Connect: Slack adds no permission layer for agents (its Slack Code governance paper, November 2026,
  in the landscape research); Slack Code can't be opened from a Slack Connect channel; vendors keep their agents off in
  Slack Connect channels and with guests by default.
- Mattermost connected workspaces, the self-hosted case: admins create a secure connection, share an invitation code
  and password out of band; messages, reactions and files sync; remote members get a shared icon; permissions are
  enforced by each server; no re-sharing; read-only invites; plugins hidden in shared channels by default; since 10.10
  unsharing deletes the channel on both.
  https://docs.mattermost.com/administration-guide/onboard/connected-workspaces.html
- Teams shared channels: people keep their home organisation's identity; the host's conditional access applies; audit
  only on the host side. https://learn.microsoft.com/en-us/microsoftteams/shared-channels
- Matrix federation: every server in a room keeps its own copy; events are signed by the origin server; power levels
  and auth rules checked on each server; `m.room.server_acl` excludes servers; missing events are fetched after an
  outage. https://spec.matrix.org/latest/server-server-api/
- Linear Asks: requests from Slack, email and forms become issues in a team's triage, with a synced thread.
  https://linear.app/docs/linear-asks · Customer requests: demand linked to issues, customers matched by email domain,
  views by tier and count. https://linear.app/docs/customer-requests
- The code: `src/CoWork.Server/Api.Auth.cs`, `Api.cs` (invites), `Access.cs` (`SeesChannel`), `Dispatcher.cs`
  (`Refusal`, `Unreachable`), `Refusals.cs`, `Boundary.cs`; [A mention that can't reach the
  agent](../mentions-that-cant-reach/README.md) (#63).

## History

- 2026-12-14 · prototype · written down and prototyped for "The Future" (the whole product's map); unknowns put to the
  user.
