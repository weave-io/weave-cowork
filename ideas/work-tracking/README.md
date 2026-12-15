# Work tracking, built in: issues, triage, cycles, goals

**Status:** prototype · **Contexts:** Work (proposed, new), Agents, Conversation, Projects · **Updated:** 2026-12-14

**In one line:** issues with states, priority, estimates, labels, sub-issues and relations; triage, cycles, goals and
board, list and timeline views, inside CoWork. Every issue is also a thread, so an agent given one already has its
harness session, sandbox and canvas.

Prototype: [`mockups/cowork/work-tracking.html`](../../mockups/cowork/work-tracking.html). It has 12 steps, free
clicking, "Viewing as" four people, seven awkward cases, dark and light, desktop and phone, and working keys (C,
Ctrl K, J/K, 1 2 3, B, ?). Screens: [`docs/screens/ideas/work-tracking/`](../../docs/screens/ideas/work-tracking/).

## Why

CoWork has threads, outcomes and (agreed, not built) tasks, but nothing to plan with: no backlog, no priorities, no
"what's in this cycle", no place where a bug reported in #support waits to be looked at. Teams that use CoWork still
need Linear, Jira or GitHub Issues next to it, and the work an agent does there is cut off from the conversation it came
from. The user's aim is "the best of Slack, Discord, GitHub and Linear without relying on any of them"
(`mockups/cowork/whole-product.html`, area `work`).

## What it could look like

1. Sam posts in #checkout-app: partial refunds are off by a cent when the order has a discount.
2. Rosa picks **Track as issue** from the post's menu. It becomes CHK-142 in Checkout app's **Triage**, and the
   post's thread is the issue's thread. The post shows a quiet line: "CHK-142 · Triage · triager is reading".
3. **triager**, a team agent, reads with CoWork's tools what the project can see. It suggests High, `refunds`, Cycle 12,
   Refunds v2 › Rounding fixed, related to CHK-131, Rosa as assignee and fixer to do it. It also flags Alex's CHK-143
   (tracked with a reaction in #checkout-deploys) as a likely duplicate, 91% alike. It can't accept, assign or close.
   Rosa accepts with key 1.
4. Rosa stays the **assignee** and gives the work to **fixer**: fixer gets a **task** on the issue (the agreed task
   state machine). Agents that won't take work from Rosa say why before she tries (reviewer takes work only from Alex).
5. fixer works in the issue's thread, in its sandbox. Its task is working, so the issue moves to **In progress** by
   itself.
6. fixer asks Rosa something. Everyone else sees "fixer is waiting for Rosa" on the issue, in every list and on the
   board. Rosa answers from **Waiting on me** without opening the issue.
7. fixer resolves its thread with an outcome and a branch. The issue moves to **In review**, not Done. fixer also
   files CHK-144 (the same bug in partial captures), which goes into Triage, not the cycle.
8. Rosa moves CHK-142 to Done on the **board**. Dragging an issue to Done while an agent still works on it asks first,
   and stops that task.
9. **Cycle 12** ends on 21 Dec. Its unfinished issues roll into Cycle 13 with their threads and tasks. People are
   counted in points, agents in spend against the project's budget.
10. **Goals** (Linear's projects) sit on a timeline with milestones, health and updates. scribe drafts an update from
    the goal's threads, and Rosa edits it.
11. An admin can **import** from Linear, Jira, GitHub Issues or a CSV file (an open question below).

Awkward cases in the prototype: a project with no issues yet; Priya, who reported CHK-138 from #support but isn't in
Checkout app (she sees its state on her post, and nothing else); done while an agent works; agents that won't take
work from you; an issue filed by an agent; an import that partly failed; nothing waiting on you.

## How it fits CoWork

- **A new bounded context, Work** (proposed name), owns issues, their states and fields, triage, cycles, goals,
  milestones, initiatives, SLAs and saved filters. Its streams are `issue-{key}`, `cycle-{id}` and `goal-{id}`.
- **Conversation is unchanged.** An issue points at a thread, and the thread still hangs off a post in a channel. An
  issue made in the tracker posts its first message in a channel the project's lead picks. Work reads `ThreadResolved`
  and posts through Conversation's contracts. It never touches posts' tables.
- **Agents does the agent part, through the agreed contract.** Giving an issue to an agent sends `GiveWork(agent,
  thread, from)` from [tasks from mentions](../../docs/architecture/event-model/mention-becomes-a-task.html) and gets
  `TaskAccepted` or `WorkRefused`. The task's states (offered, accepted, refused, working, waiting on an ask, done) are
  what the issue's rows show. **Work tracking needs tasks from mentions built first.** It builds on that state machine
  and doesn't add a second one.
- **One automation, "the issue follows its tasks":** it reads the Task states view and sends Work's `MoveIssue`
  command, only forward (Todo → In progress when a task works, In progress → In review when every task is done). A
  person closes the issue.
- **Who answers changes for issue threads:** a team agent's asks go to the issue's assignee. With no assignee, they go
  to whoever gave it the work, and then to a project lead. Today the rule is "whoever started the thread, then a lead".
  This is a change to Agents' rule, so it needs the user's yes.
- **Projects** gives Work its view of who is in a project and who leads it. An issue is seen by the project's people.
  Whoever reported it from outside sees only its state and outcome on their own post.
- **Triage by an agent:** triager is an ordinary team agent with a light sandbox template (no repository). Whatever
  starts it when an issue lands in Triage belongs to the automations area. It uses `cowork_search` and reads only what
  the project may see. New tools it would need: `cowork_issue_suggest`, `cowork_issue_file` (into Triage only).
- **Import** goes through connections (the connection packages proposal, in flight), so
  no tracker's name enters the server. Each tracker is a connection kind that can list issues.
- **Architecture model:** a planned change in `docs/architecture/model/proposals/` comes once the user agrees on a
  direction. It would add the Work context, the issue-follows-tasks automation and the crossings it removes.

Event model sketch (four kinds only):

| Command (who sends it) | Events (stream) | View and automation |
|---|---|---|
| Track as issue (a person, from a post) | `IssueOpened` (issue-CHK-142) | Triage list |
| Accept, Merge, Decline (a person in Triage) | `IssueAccepted`, `IssueMerged`, `IssueDeclined` | Issues by state |
| Assign, Set priority, Label, Plan into cycle (a person) | `IssueAssigned`, `IssuePrioritised`, `IssueLabelled`, `IssuePlanned` | Lists, board, My issues |
| Give work (a person, from the issue) → Agents | `TaskAccepted` / `WorkRefused` (task-142-fixer) | Task states → automation "issue follows its tasks" → `MoveIssue` |
| Move issue (a person, or that automation) | `IssueMoved` | Board, cycle |
| End cycle (a schedule) | `CycleEnded`, `IssuePlanned` per open issue | Cycle |
| Suggest (triager's tool) | `TriageSuggested` | Triage card |

SLA warnings are views, not events. Only an outside alert (an email) would be recorded.

## New words

All proposed; none is settled until the user agrees.

- **issue:** a piece of work in a project, with a state, followed in Work. Its discussion is a thread.
- **issue state:** Triage, Backlog, Todo, In progress, In review, Done, Cancelled.
- **assignee:** the person accountable for an issue, who answers its agents' asks. Always a person.
- **priority**, **estimate** (points, for people), **label** (shared with
  [thread states and labels](../thread-states-and-labels/README.md)).
- **triage:** where new issues wait until a person accepts, merges or declines them.
- **cycle:** a repeating time box (two weeks) that unfinished issues roll out of.
- **goal:** Linear's "project", a body of work with a target date, milestones, health and updates. CoWork's **project**
  already means the team's place, so "project" can't mean this too.
- **milestone**, **initiative** (a group of goals), **SLA**.
- **saved filter,** not "saved view": **view** is the event model's word for a projection.
- **Work** as the bounded context's name.

No word for Linear's "delegate": giving an issue to an agent is a **task**, which is already settled.

## Unknowns

1. **Who an issue is assigned to.** (a) A person is always the assignee, and agents get tasks on it (recommended;
   Linear's assignee and delegate split in CoWork's words). (b) An agent can be the assignee, like GitHub's "assign
   Copilot": simpler, but nobody is accountable.
2. **Whether an agent's outcome closes the issue.** (a) It moves the issue to In review, and a person closes it
   (recommended). (b) Done straight away. (c) A choice per project, which means more settings.
3. **Where an issue's thread lives.** (a) Any post can become an issue, and issues made in the tracker post in a
   channel the lead picks (recommended; Conversation is unchanged). (b) A forum-like channel kind where every post is
   an issue. (c) Issues without a channel, which breaks "a thread hangs off a post".
4. **Who triages.** (a) triager as a team agent that suggests, and a person accepts (recommended; light sandbox
   template). (b) A model call in the server: cheaper, but it isn't an agent and doesn't pull its own context.
   (c) People only.
5. **What agents may change.** (a) Their own task, replies, a branch, and new issues into Triage only (recommended).
   (b) Everything a contributor may change.
6. **Someone outside the project who reported it.** (a) They see its state and outcome on their post (recommended).
   (b) They can read the thread, which leaks the project's work.
7. **States: fixed or per project.** (a) Fixed, with names changeable later (recommended). (b) Jira-like workflows
   per project, which cost a workflow editor and make the issue-follows-tasks automation per project.
8. **Importing.** (a) A one-time import through a connection, with states and people mapped (recommended, after
   connection packages land; CSV as a fallback). (b) Two-way sync: against "without relying on them", and conflicts
   are hard. (c) CSV only: loses comments and relations.
9. **What changes for existing data:** nothing is rewritten. Existing threads stay threads, and "Track as issue" works
   on an old thread too, keeping its outcome. Issue keys are per project (`CHK-`), and their prefix is a new project
   setting.

## What it would take

Thin slices, in order. Each one needs the one before it. Slice 2 also needs tasks from mentions.

1. **Issues from posts.** "Rosa turns Sam's post into CHK-142, sets High and herself, and finds it in Checkout app's
   issues." Work (new), Conversation, Projects.
2. **Agents on issues.** "Rosa gives CHK-142 to fixer. It moves to In progress by itself, shows 'waiting for Rosa',
   and goes to In review on fixer's outcome." Work, Agents.
3. **Board, filters, saved filters, keys.** "Sam saves 'Agents working', drags an issue on the board and does it all
   from the keyboard." Work, web.
4. **Triage and SLAs.** "Alex reacts with the issue emoji in #checkout-deploys. triager flags it as a duplicate of
   CHK-142, and Rosa merges it with key 2." Work, Agents, with automations.
5. **Sub-issues and relations.** "fixer files CHK-144 into Triage as a sub-issue. Blocked-by holds a task until its
   blocker is done." Work, Agents. This is where the [tasks queue](../tasks/README.md) idea joins.
6. **Cycles.** "Cycle 12 ends, and four issues roll into Cycle 13, tasks and all." Work.
7. **Goals, milestones, timeline.** "Rosa posts Refunds v2's update that scribe drafted." Work, Artifacts.
8. **Import.** "Alex moves Lumen's Linear team in: 409 of 412 issues, people mapped." Work, Connections.

## Where it came from

- The whole-product map, area `work` (`mockups/cowork/whole-product.html`), and the research in
  [`sources/collaboration-landscape.md`](../sources/collaboration-landscape.md), section 4 (Linear) and capability area 3.
- Linear: conceptual model (https://linear.app/docs/conceptual-model), cycles and rollover
  (https://linear.app/docs/use-cycles), triage and Triage Intelligence (https://linear.app/docs/triage,
  https://linear.app/docs/triage-intelligence), SLAs (https://linear.app/docs/sla), Asks
  (https://linear.app/docs/linear-asks), project milestones and updates (https://linear.app/docs/project-milestones,
  https://linear.app/docs/initiative-and-project-updates), agents as delegates
  (https://linear.app/docs/agents-in-linear).
- GitHub Issues and Projects: sub-issues, issue types, board, table and roadmap layouts
  (https://blog.github.com/changelog/2025-04-09-evolving-github-issues-and-projects/).
- Related ideas: [tasks](../tasks/README.md), [thread states and labels](../thread-states-and-labels/README.md),
  [agents that start themselves](../agents-that-start-themselves/README.md),
  [sync with other tools](../sync-with-other-tools/README.md); the agreed
  [mention becomes a task](../../docs/architecture/event-model/mention-becomes-a-task.html) board.

## History

- 2026-12-14 · prototype · written down with a clickable prototype, from the whole-product map ("The Future" session).
