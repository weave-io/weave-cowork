# Automations: work that starts without a mention

**Status:** built, all but slice 7 (triggers from outside tools, waiting for connection packages) · **Contexts:** Automations, Agents, Conversation, Identity, Connections · **Updated:** 2026-12-15

**In one line:** a lead says "whenever this happens, give that work to this agent" (on a post, a reaction, a form, a
schedule, a webhook or a service's post), and every run is kept, can be read step by step, and can be tried again.

Agreed on 15 December 2026: the user said "build it", taking all seven recommendations below. Planned change: `docs/architecture/model/proposals/automations.c4`; board: `docs/architecture/event-model/automations.html`.

Prototype: [`mockups/cowork/automations.html`](../../mockups/cowork/automations.html) (a 19-step walk-through you can
also click through freely: dark and light, desktop and phone). Research: [`research.md`](research.md). It fleshes out two
seeds, [agents that start themselves](../agents-that-start-themselves/README.md) and
[CI and deployments that post as themselves](../ci-and-deployments-post/README.md), and is the "Automations and
workflows" area of the whole-product map (`mockups/cowork/whole-product.html`).

## Why

Today an agent works only when someone mentions it (`Dispatcher.Post` starts every thread). Nothing in CoWork runs on a
schedule for people, takes a webhook, or lets a CI job post: there are no schedules, webhooks or service callers in
`src/CoWork.Server`. The only automations are CoWork's own, in the code (`Connections/AccessAutomations.cs`, a
`BackgroundService` that works through a view and sends commands). Triage ("look at every failed deploy"), digests
("Fridays at 16:00") and alerts from monitoring all need a person to remember to mention an agent.

## What it could look like

1. **CI posts as itself.** Alex (admin) adds the service *checkout-app CI* under Server settings › Services: it trusts
   OIDC tokens from the repository's issuer where `repository` is `lumen/checkout-app` and `ref` is `refs/heads/main`,
   and it may post in #deploys. The deploy job posts with its own short-lived token; nothing is stored. A pull
   request's run is refused (its ref doesn't match).
2. **Triage in #deploys.** A deploy fails. Rosa's automation *Triage failed deploys* gives it to fixer. The thread says
   who started it ("Rosa's automation, run 41") and who answers fixer's asks (Rosa). fixer reads the post and the log
   itself and asks before pushing. CI retries and fails again three minutes later: same commit within 30 minutes, so it
   joins the same thread instead of starting a second agent.
3. **The list and the builder.** Checkout app's automations each read as one sentence. The builder is *when → if →
   then*, with who answers, limits (10 runs an hour, the project's budget, no loops) and **Try it on past events**: the
   automation's view replayed over stored events, sending nothing.
4. **Runs.** Grouped, skipped by the hourly limit, skipped because the post came from its own run, waited for a pool,
   failed. Run 39 is a stream you can read: fixer finished, the status page answered 503 three times; *Try again*
   resends only that step with the same idempotency key.
5. **A webhook from a monitoring tool.** Beacon posts to a signed address (Standard Webhooks). Deliveries show what
   matched, what didn't, and one refused for a bad signature. The alert posts in #checkout-alerts as the automation;
   researcher gets the work and finds fixer's thread instead of starting a second investigation; 12 more alerts with
   the same name join that thread.
6. **A form.** Sam fills in *Report a checkout bug*; it posts as Sam and fixer takes it. Sam answers fixer's asks.
7. **An agent drafts, a lead turns on.** Rosa asks scribe for a weekly digest. scribe can't start itself, so it drafts
   *Friday digest*; Rosa reviews and turns it on. On Friday the run waits at an approval step ("Post scribe's digest
   in #general?"); Rosa presses *Post it* and it posts as scribe, "via Friday digest".
8. **Without rights.** Priya (contributor) sees every automation and run, but can't change one. A new project starts
   with "No automations yet" and four templates.

## How it fits CoWork

AGENTS.md already defines an automation: it **reads a view and produces commands**. A lead's automation is the same
thing, made without code, so the event model needs nothing new:

- **When / if** define the automation's to-do view: which events fill it, its filter, and a grouping key (one open run
  per key; a repeat joins it). A schedule is a clock's tick coming in as a command; a webhook delivery is an outside
  system's message, recorded as `WebhookReceived` after its signature is checked.
- **Then** is the commands it sends, one at a time, each decided by its own context as if a person had sent it:
  `Give work` (Agents, from the agreed tasks design in `docs/architecture/event-model/mention-becomes-a-task.html, built`), `Post` (Conversation),
  `Ask for approval`, `Send webhook`. Give work checks the grant against the person the automation runs for, so a
  personal agent that takes work only from its owner can only be used by its owner's automations.
- **A run** is a stream (`run-triage-41`): `RunStarted`, the commands, `StepDone`/`StepFailed`, `RunFinished`. Try
  again resends a failed step's command with the same key; a run keeps the version of the automation it started with.
- **Loops:** posts made in an automation's own runs never start it again, and AGENTS.md's three agent turns without a
  person still apply in every thread a run opens.
- **Outside content:** a webhook's fields and a service's post reach an agent marked as content from that source, not
  as instructions. Prompts name the post; they don't paste it (rule 3, agents pull context).
- **Services** (CI) belong to Identity: a third kind of caller, known by an OIDC issuer and claims, with presets
  (GitHub Actions, GitLab CI, Forgejo, a Kubernetes service account, any issuer) kept as data, not code. A service's post
  is an ordinary `MessagePosted` with a service author. It isn't a member: it can't be mentioned or given work.
  Decided on 15 December 2026: a service's @-mention of a person does reach that person's mentions (Activity); it still
  starts no agent.
- **Events from outside tools** ("a check fails on a pull request", "a Linear issue changes state") come through
  connections; they wait for the connection packages proposal (in flight) to say how a connection kind reports events.

Architecture: this adds a bounded context (if the user agrees, unknown 2) and an extension point for trigger sources.
The planned change (a `diff` in `docs/architecture/model/proposals/`) and its event-model board come once a direction is
agreed.

## New words

Settled on 15 December 2026 (in AGENTS.md):

- **automation**: already the event model's word (reads a view, produces commands); a lead's automation is one, made
  on screen. One meaning.
- **trigger**: what puts an item on an automation's to-do list (a post, a reaction, a form, a schedule, a webhook, a
  service's post, an outside tool's event).
- **step**: one command a run sends.
- **run**: one item of an automation's to-do list, worked through, with its own stream.
- **approval**: a step that waits for a person's answer. Its card looks like an ask, but it's the automation asking,
  not an agent.
- **webhook** (incoming, outgoing): always qualified.
- **service**: a caller that is neither a person nor an agent, known by its OIDC issuer and claims. Always "a service
  such as checkout-app CI", never bare, because **canvas service** exists. The seed's **grant** is dropped: the code
  already uses "grant" for an agent's grant.
- **form**: a set of questions in a channel; filling it in posts as you and can trigger an automation.

## Unknowns

1. **Who answers for a run nobody started.** (A) The automation names one person, by default whoever made it; if they're
   away or leave, the project's leads. (B) Always the leads, first to answer. (C) Whoever caused the trigger when it's a
   person, else A. **Recommend A** (Linear also requires a named person): one name on every card; costs a fallback rule
   and a notice when someone leaves.
2. **Where automations live.** (A) A new bounded context, Automations. (B) Inside Agents. **Recommend A**: webhooks,
   schedules, approvals and posts aren't an agent's settings, and steps only send other contexts' commands.
3. **Who may make and turn them on.** (A) Leads make and turn on; agents and contributors may draft; everyone in the
   project sees them and their runs. (B) Anyone in the project, within limits. **Recommend A**: an automation spends
   the budget unwatched.
4. **Who is the author of what an automation posts.** (A) An agent's words post as the agent "via" the automation;
   fixed text and webhook alerts post as the automation (its own mark, an AUTOMATION chip; not a member). (B)
   Automations never post. **Recommend A**.
5. **Services: the word and what they may do.** (A) "Service", posting only, in channels an admin names; its mention
   doesn't start an agent. (B) "Workload", which may also read its channels. **Recommend A**.
6. **Outgoing webhooks.** (A) Only to hosts an admin allows, signed with Standard Webhooks, 3 tries over 30 minutes, then
   the run fails with Try again. (B) Any https address. **Recommend A** (the server can reach inside addresses).
7. **Limits' defaults.** 10 runs an hour per automation, one open run per grouping key, runs kept 90 days. Devin
   defaults to 50 an hour; GitHub Actions allows one running and one pending per concurrency group. **Recommend** these
   defaults, changeable by a lead.

What changes for existing data: nothing. Automations, runs, services and webhooks are new streams; existing threads,
posts and stored event names stay as they are.

## What it would take

Thin slices, in order. Slice 1 needs the agreed tasks design (Give work) built first.

1. **Channel triggers and Give work.** Contexts: Automations (new), Agents, Conversation. *Demo: a failed deploy posted
   in #deploys starts fixer's thread, which says "Rosa's automation" and sends fixer's asks to Rosa.*
2. **Runs, grouping and limits.** *Demo: a retry of the same commit joins the open thread; a burst of 23 posts starts 10
   runs and says the rest were skipped; run 41's page lists its steps and events.*
3. **Schedules and approval steps, and agents drafting.** *Demo: scribe drafts Friday digest, Rosa turns it on, and on
   Friday it waits for her "Post it" before posting in #general.*
4. **Incoming and outgoing webhooks.** Contexts: Automations, Identity (signing secrets, kept like model provider keys).
   *Demo: Beacon's critical alert posts in #checkout-alerts and researcher takes it; a bad signature is refused; a 503
   from the status page fails the step and Try again sends it once.*
5. **Services (CI posting with OIDC).** Context: Identity. *Demo: the deploy job posts in #deploys with its own token;
   a pull request's run is refused.* Independent of slices 1–4; could go first if wanted.
6. **The builder's replay and forms.** *Demo: "Try it on past events" shows the 3 runs it would have made in 14 days;
   Sam's form posts as Sam and fixer takes it.*
7. **Triggers from outside tools**, after connection packages say how a connection kind reports events. *Demo: a
   failed check on a pull request gives the work to fixer.*

## Where it came from

- The user's whole-product request (14 Dec 2026), the area "Automations and workflows" in
  `mockups/cowork/whole-product.html`.
- The two seeds above (Vercel board, 3 Dec 2026).
- [`research.md`](research.md): Slack Workflow Builder, GitHub Actions (environments, concurrency, OIDC), Linear
  Automations, Zapier/n8n/Make (run history, replay, approvals), Standard Webhooks, Cursor, Notion and Devin
  automations; and `ideas/sources/collaboration-landscape.md`, section 7.

## History

- 2026-12-14 · prototype · clickable prototype and unknowns, from the Fleet session "CoWork: automations and workflows
  (prototype)", started by "The Future".
- 2026-12-15 · agreed · the user said "build it" (all seven recommendations); planned change and board drawn; tasks from mentions started in its own session, as slice 1 needs Give work.
- 2026-12-15 · building · slice 5 built: services (CI posting with its own OIDC token), `docs/services.md`; the services part of the planned change applied to `contexts/identity.c4`.
- 2026-12-15 · decided · a service's @-mention of a person reaches that person's mentions; it still starts no agent.
- 2026-12-15 · building · slice 1 built: channel triggers and Give work (the Automations context, `src/CoWork.Server/Automations/`), the list, the builder and the thread line; applied to `contexts/automations.c4`.
- 2026-12-15 · building · slice 2 built: grouping keys and windows (RunGrouped), the hourly limit and the loop guard's skips (RunSkipped), runs kept 90 days, Runs and a run's page, a failed run's line in Activity.
- 2026-12-15 · building · slice 3, part 1 built: schedules (ScheduleDue; a missed time runs once), approval steps (who answers only; 24 hours), and the Post step (fixed text as the automation, or an agent's answer as the agent, via the automation).
- 2026-12-15 · building · slice 3 built: agents draft automations (`cowork_draft_automation`); a draft does nothing until a lead turns it on (its card in the thread, "Review and turn on").
- 2026-12-15 · building · slice 4 built: incoming webhooks (POST /hooks/{id}, Standard Webhooks, secrets shown once and kept encrypted, deliveries and the last payload's fields) and outgoing webhooks (admins' allowed hosts, signed, 3 tries over 30 minutes, Try again).
- 2026-12-15 · building · slice 6 built: Try it on past events (the to-do replayed over 14 days, sending nothing) and forms (in the composer's +, posting as the person; "whoever caused it" answers). Slices 1 to 6 are built; slice 7 waits for connection packages.
- 2026-12-15 · building · Pause built: an automation whose agent can't take work in the project any more is paused with why (the list's Needs someone, the builder, Activity) until a lead turns it on again.
- 2026-12-15 · built · CoWork's other triggers from the prototype's menu: a reaction on a post (any emoji but Agents' signals 👀 ✅ 🛑), a thread resolved, an ask or approval that waits longer than a time, and someone joining the project; each in one channel or anywhere in the project, each in Try it on past events. Everything agreed is built except slice 7, which waits for connection packages.
- 2026-12-15 · built · a resolved thread may be limited to the agent that resolved it; a reaction on a post one of the automation's own runs made never starts it again (the loop guard).
- 2026-12-15 · built · agents draft every trigger kind (cowork_draft_automation); a drafted webhook gets its address and secret when a lead turns it on, shown once; a drafted form lists its questions on the draft card.
