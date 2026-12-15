# Agent mission control: running a team of agents from one place

**Status:** prototype · **Contexts:** Agents, Projects, Runners, Sandboxing, Connections · **Updated:** 2026-12-14

**In one line:** every agent's tasks across projects, the asks waiting on you, what agents cost and how their work
turned out, which agents exist, the guidance they all follow and what each may use, with pause, take over and hand back.

Prototype: [`mockups/cowork/mission-control.html`](../../mockups/cowork/mission-control.html) (▶ Play walks through it;
switch between Alex, Priya and Sam). Screenshots: [`docs/screens/ideas/mission-control/`](../../docs/screens/ideas/mission-control/).

## Why

CoWork knows a lot about its agents, but only thread by thread. An admin who comes back on Monday can't see what
happened over the weekend, which asks wait on them, or which agent is stuck. A lead running four agents in one channel
can't see them side by side, stop one that's going in circles, or step in and hand the work back. Nobody can see what
an agent costs across projects, or whether its work was kept.

What exists today (facts from the code):

- Thread status (`working`, `waiting`, `starting`, `done`, `lost`): `src/CoWork.Server/ThreadStatus.cs`.
- Asks go to whoever answers: a personal agent's owner; for a team agent, whoever started the thread, then the project's
  leads after 30 minutes (`Dispatcher.Answerers`, `Dispatcher.LeadAfterMs`, `Asks.cs`).
- Budgets per project month and per thread, in tokens and dollars, enforced by the gateway (`Budgets.cs`).
  `model_usage` already records agent, thread, project and model for every turn; a model provider that reports no cost
  (GitHub Copilot) is held by token caps. Personal agents aren't counted.
- Pause all agents, per project (`ProjectAgentsPaused`, `Sandboxes.PauseProject`): sandboxes suspend, messages wait.
- An agent's turns, tool calls, failures and runner connections (`ActivityProjection.cs`, the agent's Activity dialog).
- `ThreadReopened` and `ThreadResolved` events, from which "redone" and "kept" can be read.
- Agreed, not built: **tasks** from mentions, a state machine in Agents
  (`docs/architecture/event-model/mention-becomes-a-task.html, built`). Mission control is a view over tasks, so it needs them.
- Not there: any view across projects, a stop button for a turn, pausing one task or one agent, spend per agent or
  per person, agent caps, quality, guidance, per-agent policy, take over.

## What it could look like

Mission control is a new section on the rail, with Tasks, Needs you, Spend, Quality, Agents and Guidance, and filters
by project and agent.

1. **Alex on Monday, 08:40.** One sentence about the weekend: 23 done, 2 failed, 3 waiting on him, $214 spent, and
   Research will reach its budget in two days. The asks waiting on him come first, as the same cards as in a thread,
   so he answers builder's request to write to `lumen/platform` without opening the thread.
2. **Waiting on others.** researcher has waited 2 h 10 min for Rosa, and she's Research's only lead, so nobody else can
   answer. Alex reminds her (a notification she reads, nothing posted).
3. **Failed.** reviewer's sandbox was lost when pool-02 was removed; Alex starts it afresh. A failed harness gets Try again.
4. **Spend.** December's budgets with a forecast ("reaches its cap on 16 Dec"), by agent (tasks, working time, per task)
   and by who gave the work, with how long agents waited on each person. Copilot shows tokens; personal agents say
   "not counted".
5. **Agents.** A catalogue: kind, harness, model, projects, who answers, open tasks, guidance version. fixer's
   **policy**: allowed models, a ceiling on connections (GitHub write, Linear read), whether it may ask for more, and a
   monthly cap. Its boundary updates as sentences.
6. **Guidance.** Text for all agents (admins) and per project (leads), with versions. Alex publishes v8; running tasks
   keep v7, new tasks get v8.
7. **Priya, lead of Checkout app,** sees her four agents (fixer, reviewer, researcher, scribe) as lanes, with Sam's
   personal agent otto. fixer's refund fix has been reopened twice and is at $3.10 of $4.00: she **pauses** it, **takes it
   over** (fixer stops, the workspace is pushed to `fixer/refund-rounding` through the git proxy), pushes a commit and
   **hands it back** with a note, which reaches fixer's harness session as a `<cowork-message from="@priya">`.
8. **Quality** over 30 days, per agent: kept, redone, reverted, failed, median time, and the tasks behind the numbers.
9. **Sam, a contributor,** sees a thread in a channel he isn't in as "a private thread", can't pause work someone else
   gave, and answers reviewer's ask (Priya could too, since it's waited over 30 minutes).

## How it fits CoWork

Mission control is **views**, plus a few **commands**. No new bounded context: Agents owns tasks, so it owns the board.

- **Views:** Task board (task events from Agents, thread titles from Conversation, turn events from Runners); Asks
  waiting (PermissionRequested, Granted, Denied); Spend (ModelUsageRecorded, already keyed by agent, thread and project,
  joined with who gave the task); Quality (ThreadResolved, ThreadReopened, TurnFailed, SandboxLost, and a revert reported
  by a git host connection); Catalogue (AgentCreated, AgentEdited, AgentAddedToProject).
- **New commands and events (names proposed):** Pause task / Resume task, Pause agent; Stop turn (the runner sends ACP
  `session/cancel`); Take over / Hand back (Agents; Connections' git proxy pushes the workspace; Conversation shows
  "taken over by Priya"); Publish guidance (`GuidancePublished` in a `guidance-server` or `guidance-project-N` stream);
  Set agent policy (`AgentPolicySet`); Remind (a notification, so a view, not an event).
- **Runners** install the guidance file in the workspace, as the cowork-design skill is installed today, and
  `cowork_guidance` serves it over MCP. Rule 3 holds: nothing is pasted into a prompt.
- **Policy is a ceiling.** The gateway checks models, the tool gateway and git proxy check connections, and a project's
  standing access can only narrow it.
- **Who answers approves goes further.** GitHub's Agent HQ gates at the pull request, Linear sends questions back into
  the issue, and Slack Code adds no permission layer. CoWork routes each risky step to one named person with a fallback,
  and mission control lets **the same people** pause, take over and hand back.
- Architecture: the task board and its commands extend `docs/architecture/event-model/mention-becomes-a-task.html, built`. A planned change in
  `docs/architecture/model/proposals/` comes once the user agrees a direction.

## New words

Proposed, none settled:

- **mission control**: the section that shows every agent's work you may see.
- **pause** (a task, an agent): the sandbox suspends with its workspace kept, and replies wait. Today's "Pause all agents"
  is the project-wide one.
- **take over** / **hand back**: a person holds a task's workspace while its agent stops, then returns it with a note.
- **guidance**: versioned text every agent gets (for all agents, per project). Distinct from an agent's **instructions**.
- **policy** (an agent's): the ceiling on its models, connections, asking for more and monthly spend.
- **kept**, **redone**, **reverted**: how a done task turned out.
- **given by**: the person whose mention gave a task (for a team agent, also who answers).

## Unknowns

1. **Where it lives.** (A) A rail section of its own (recommended; one place, as Agent HQ does). (B) Tabs in People and
   the agent profile: cheaper, but nothing spans projects. (C) Per project only: leads get it, admins don't.
2. **Who may pause, stop and take over.** (A) Whoever answers for the task, the project's leads and admins
   (recommended; the same people who approve). (B) Leads and admins only. (C) Anyone in the project.
3. **What taking over gives you.** (A) The agent stops, the workspace is pushed to a branch through the git proxy, and
   you work from your machine or the Changes canvas, then hand back with a note (recommended; Devin's pattern, nothing
   new in the sandbox). (B) A terminal into the sandbox in the browser: a new canvas kind and a bigger security surface.
   (C) Stop and reassign only, without the workspace.
4. **New task states.** The settled machine is offered, accepted, refused, working, waiting on an ask, done. Add
   **paused**, **taken over** and **failed** (ended without an outcome)? Recommend all three.
5. **Quality signals.** (A) From CoWork's own events: kept, redone, failed (recommended first). (B) Plus reverted,
   reported by the git host connection kind (needs events coming in from outside tools). (C) Plus people rating outcomes.
6. **Cost per person.** (A) Admins see everyone, leads their projects, people themselves (recommended). (B) Everyone
   sees everything. (C) No per-person view. It also shows how long agents waited on each person.
7. **Guidance.** Reaches the harness as a file in the workspace and through `cowork_guidance` (recommended; a prompt
   would break rule 3). Running tasks keep the version they started with (recommended) or switch at once.
8. **Agent caps.** A monthly cap per agent on top of project budgets, with a forecast (recommended), or project budgets
   only.
9. **An answerer who's away.** Today leads take over after 30 minutes, but a project with one lead has nobody. Show
   "nobody else can answer" and suggest a second lead (recommended first); a **cover** person (proposed word) later.
10. **Phone.** Read, answer asks, pause and stop (recommended); policy and guidance are desktop work.

## What it would take

Tasks from mentions (agreed) come first. Then, in thin slices:

1. **One board and asks waiting on you.** Alex answers two asks on Monday without opening a thread. Agents, Conversation.
2. **Stop, pause and resume** a turn, a task or an agent. Priya pauses fixer's task and resumes it; its sandbox
   suspends and comes back. Agents, Runners (ACP cancel), Sandboxing.
3. **Spend per agent, project and person, agent caps, forecasts.** Alex sees Research will reach its cap on 16 Dec and
   raises it. Projects, Agents, the gateway.
4. **Catalogue and agent policy.** Alex limits fixer to two models and Linear read only, and its boundary says so.
   Agents, Connections, the gateway.
5. **Guidance with versions.** Alex publishes v8; new tasks get it, running tasks keep v7. Agents, Runners.
6. **Take over and hand back.** Priya takes over, pushes a fix, hands back with a note, and fixer picks up. Agents,
   Runners, Connections (git proxy), Conversation.
7. **Quality.** Priya sees fixer's six redone tasks and why; reverted follows once the git host reports reverts. Agents,
   Connections.

## Where it came from

- The user's whole-product request (14 Dec 2026), the map `mockups/cowork/whole-product.html` (area `mission`), and
  [`sources/collaboration-landscape.md`](../sources/collaboration-landscape.md).
- GitHub Agent HQ (28 Oct 2025): https://blog.github.com/news-insights/company-news/welcome-home-agents/ ; managing
  sessions (steer, stop, shared logs): https://docs.github.com/en/copilot/how-tos/copilot-on-github/use-copilot-agents/manage-and-track-agents ;
  agent control plane GA (26 Feb 2026): https://blog.github.com/changelog/2026-02-26-enterprise-ai-controls-agent-control-plane-now-generally-available/ ;
  budgets with per-user hard stops: https://docs.github.com/en/copilot/concepts/billing-and-usage/organizations-and-enterprises/budgets
- Linear: delegate vs assignee and guidance with history, https://linear.app/docs/agents-in-linear ; session states and
  activity types, https://linear.app/developers/agent-interaction ; stop signal, https://linear.app/developers/agent-signals
- Slack Code governance (24 Nov 2026), "no permission layer": https://slack.com/blog/developers/governance-of-slack-code
- Take over and hand back in Devin: https://docs.devin.ai/work-with-devin/devin-session-tools ; Cursor's cloud agents
  run as the teammate steering them (7 Dec 2026): https://cursor.com/changelog/multiplayer-slack
- Quality and spend elsewhere: Claude Code analytics (accepted lines, PRs, no revert metric),
  https://code.claude.com/docs/en/analytics ; Factory's Agent Effectiveness (attribution by user, "undoing" as friction),
  https://factory.com/news/agent-effectiveness
- Gaps nobody fills, which are CoWork's opening: routing a risky step to a named person with a fallback; cost and
  quality per person who gave the work; reverted and redone work; guidance versions tied to outcomes; a handover with a
  lock.
- Related ideas: [tasks](../tasks/README.md), [thread states and labels](../thread-states-and-labels/README.md).

## History

- 2026-12-14 · prototype · researched and prototyped in the "The Future" round, one of eleven capability areas.
