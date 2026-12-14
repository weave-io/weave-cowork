# Changes and reviews: a thread's work becomes a change request that people review

**Status:** prototype · **Contexts:** a new one (Code review, proposed), Connections, Sandboxing, Projects, Conversation, Artifacts · **Updated:** 2026-12-14

**In one line:** when an agent's or a person's thread ends in a change, it becomes a change request in that thread:
a reviewing agent looks first, people leave notes on lines that the agent answers in its own harness session, checks
run in a sandbox, main's rules say who must approve, and a merge queue merges it.

Prototype: [`mockups/cowork/changes-and-reviews.html`](../../mockups/cowork/changes-and-reviews.html) (12 steps with
Play, free clicking, a Repository switch for "in CoWork" or "on GitHub", dark/light, desktop/phone). Screenshots:
[`docs/screens/ideas/changes-and-reviews/`](../../docs/screens/ideas/changes-and-reviews/). Research with sources:
[`research.md`](research.md). Area `review` on the whole-product map (`mockups/cowork/whole-product.html`).

## Why

CoWork already has most of a change: a thread's workspace, the Changes canvas (the diff against the branch base,
`WorkspaceChangesReader.cs`, `ChangesView.vue`), Preview, and the git proxy, which pushes only to the thread's own branch
`cowork/<thread>` and records `BranchPushed` (`Connections/GitProxy.cs`). What's missing is everything after the push: there's
no review, no notes on lines, no checks, no rules for main and no merge. Today a person leaves CoWork for GitHub to do
those, and the agent that wrote the change doesn't hear what reviewers said unless someone pastes it back. The Forge
example (`examples/canvas-services/forge`) shows a pull request beside a thread, but it's read-and-merge only.

## What it could look like

1. Rosa asks `@fixer` in #checkout-app to stop refunds rounding each line. fixer works, pushes `cowork/t-412`, and
   opens **CR 18** (a tool, `cowork_open_change`). The thread gets a change request card: branch, files, +/−, and what
   it waits on. Beside it, the change request canvas: Overview, Files, Checks.
2. **reviewer**, the project's reviewing team agent, reviews first in a read-only sandbox and leaves two notes on lines.
   Its review is comments only: it never counts as an approval.
3. **Checks** from `.cowork/checks.yml` run in a check sandbox on pool-01 (the project's network list, no secrets): lint
   and types pass, tests fail. The failure reaches fixer's harness session like a note.
4. **Sam**, a code owner of `src/payments/**` (from `CODEOWNERS`), clicks line numbers, writes a note, and asks for changes.
5. Each note reaches **fixer's harness session** as a message saying who wrote it and on which lines. fixer answers each
   note, pushes `7c1e2a4` (to its own branch only, as today), and the checks run again. Notes follow their lines when
   the code moves.
6. Checks pass; reviewer resolves its notes, Sam resolves theirs and approves. Every rule is met.
7. Rosa presses **Merge when ready**. The merge queue tests CR 18 on top of CR 17, merges both, and the thread resolves
   with its outcome. With the repository on GitHub, CoWork merges through the pull request it opened there.
8. Each project has a **Changes** list (from agents and people alike, each saying what it waits on) and everyone has
   **Reviews for you**.
9. **Rules for main** in project settings: approvals (people only, code owners), required checks, every note resolved,
   a new push dismisses approvals, merge through the queue, and whether agents may ask to merge.
10. **Code search** across the repositories you can reach (text, regex, `symbol:`); agents use `cowork_search_code`.
11. Awkward cases: someone without access, a code owner away, main moved underneath, a pool offline, a change too big to
    show, two agents going round in circles (stopped after 3 turns), an agent asking to merge, no change requests yet.
12. The open question: where git lives.

## How it fits CoWork

- **A new bounded context, Code review (proposed name)**, owning change requests, reviews, notes, approvals, branch
  rules, code owners and the merge queue. Its stream is `change-<id>`. It talks to:
  - **Connections:** where the repository lives is a git host kind. Merging, opening the host's pull request and reading
    the host's CI are new operations on the git host kind contract. CoWork's own git would be one more git host kind,
    so nothing else changes when it arrives. No vendor's name in Code review.
  - **Sandboxing:** a check is a sandbox from a check template on a pool, run to completion; reviewer's review runs in
    a read-only sandbox (a new mount mode).
  - **Agents / Runners:** a note on an agent's change becomes a prompt to that agent's harness session (rule 4, "say
    who's speaking"), and the loop limit (rule 6) counts agent turns on notes too.
  - **Conversation:** the card and the activity lines in the thread; a change request's thread is the thread that made it.
  - **Artifacts:** the change request canvas is a built-in canvas kind next to Changes and Preview.
  - **Projects:** repositories, the code index for search.
- **Event model sketch.** Commands: Open change request, Submit review, Add note, Answer note, Resolve note, Approve,
  Merge when ready, Record check result (from the check sandbox). Events: `ChangeRequestOpened`, `ReviewSubmitted`,
  `NoteAdded`, `NoteAnswered`, `NoteResolved`, `ApprovalGiven`, `ApprovalDismissed`, `CheckStarted`, `CheckFinished`,
  `ChangeQueued`, `ChangeMerged`, `ChangeClosed`. Automations: whenever a change request's branch is pushed
  (`BranchPushed`, built), start its checks and dismiss stale approvals; whenever a note lands on an agent's change, prompt
  its harness session; whenever every rule is met and Merge when ready is on, queue it; the queue merges in order.
- **Changes to the architecture model** once a direction is agreed: a new context with its parts, the git host kind
  contract growing merge/pull-request operations, a check sandbox in Sandboxing, and a planned change (diff) in
  `docs/architecture/model/proposals/` with the flows above.
- **Doesn't duplicate:** issues and boards (the work-tracking area), automations, connection packages (in flight),
  writing together (notes on a canvas share the "note that follows text" idea from
  [quotes and notes](../quotes-and-notes/README.md)).

## New words

All proposed; none is settled until the user agrees.

- **change request** (`CR 18`): a proposed change of one branch into another, with its reviews, notes, checks and
  merge; the outcome of a thread. "Pull request" stays the name for the host's own thing on GitHub. Not to be confused
  with the **Changes** canvas, the live diff of a workspace.
- **review**: one reviewer's pass over a change request: comment, ask for changes, or approve (people only).
- **note**: a comment on one or more lines of a change, with its replies, resolved or not. Not "review thread": thread is
  Conversation's word.
- **approval**: a person's yes; an agent's review never is one (unless the user decides otherwise, below).
- **check**: a command run against a change request in a check sandbox, passed or failed.
- **branch rule**: what a branch requires before a change request merges into it.
- **code owner**: a person who must approve changes to the paths they own, from `CODEOWNERS`.
- **merge queue**: merges change requests into a branch in order, each tested on top of the ones ahead of it.

## Unknowns

1. **Where git lives (the big one).**
   - **A. CoWork hosts git.** Works with no outside host and offline. Costs: CoWork takes on storage, backups and repair
     of repositories; a git server in CoWork (plain `git http-backend` gives only fetch and push behind CoWork's sign-in;
     LibGit2Sharp is client-only, so the server runs `git` itself; Forgejo/Gitea would be a second app, and Forgejo is GPLv3+);
     most companies won't move off GitHub.
   - **B. Always a connected git host,** mirroring its pull requests. Costs: relies on GitHub/GitLab/Gitea, which the user
     said CoWork shouldn't; needs the host's webhooks (CoWork takes none today) and its rate limits (GitHub: 5,000–12,500
     requests an hour per installation, 80 content writes a minute); each host kind maps reviews differently.
   - **C. Both, with review always in CoWork** (recommended). The change request, notes, checks, rules and queue are
     CoWork's whatever the host; where the repository lives is a git host kind, and CoWork's own git is one more kind,
     added later without touching reviews. Costs: two merge paths; reviews made on GitHub itself only come in with the
     sync (later); A's cost arrives in a later slice.
2. **With a connected host, what happens there?** (1) CoWork opens the host's pull request too and merges through it,
   so the host's protection and CI still apply (recommended; the GitHub App needs the pull-request permission, it has
   only contents today); (2) CoWork pushes to main itself (goes around the host's rules, needs push rights to main);
   (3) two-way sync of the host's reviews (the [sync idea](../sync-with-other-tools/README.md), later).
3. **Does an agent's review count as an approval?** Never (recommended for now); or a branch-rule switch an admin
   turns on, as GitHub did for Copilot in October 2026 (its approval then counts, and a push dismisses it). Never would
   still let the switch come later.
4. **May an agent merge?** No, only a lead or contributor presses Merge (recommended); or an agent may ask, which
   becomes an ask to whoever answers for it (the Forge's merge ask already works that way); never merging on its own.
5. **Do notes go to the agent by themselves?** Yes, every note on an agent's change goes to its harness session
   (recommended; Copilot, Devin and Bugbot all work this way); or only when someone @mentions it. Either way the
   3-turn loop limit applies (Bugbot also stops at 3; Devin warns about bot-to-bot loops).
6. **Where checks are defined and what they may reach.** `.cowork/checks.yml` in the change, run in a check sandbox with
   the project's network list and no secrets, with changes to `.cowork/**` needing a code owner (recommended); or
   checks set in project settings; or only the host's CI (GitHub Actions) when the repository is there.
7. **Merge queue in the first slices?** Recommended: "Merge when ready" (merge once green) first, the queue a later
   slice. GitHub's queue tests base + everything ahead + the change, and drops a failing one; GitLab's merge trains do
   the same up to 20 deep.
8. **Code owners:** `CODEOWNERS` in the repository, in GitHub's format, read from the base branch (recommended), or set
   in project settings. Owners are people; agents can't be owners.
9. **Code search:** an index process that connects out, like a pool, built on zoekt (Apache-2.0; its index is about 3×
   the code on disk) (recommended), or `git grep` per repository in a sandbox (no index, slow, one repository at a time).
10. **Stacked changes** (Graphite, Gerrit): not in the first version (recommended).

**What changes for existing data:** nothing is rewritten. `BranchPushed` events stay as they are and become what starts
checks. Existing threads with pushed branches can open a change request from their branch. The Forge example stays an
example.

## What it would take (thin slices, in order)

1. **A change request from a thread, on a connected GitHub repository.** `cowork_open_change`, the card in the thread,
   the canvas (Overview, Files from the pushed branch), Merge, through the host's pull request. *Demo: fixer's fix
   becomes CR 18 in its thread, and Rosa merges it into main with one button.* Code review (new), Connections, Artifacts,
   Conversation.
2. **Reviews and notes on lines.** People review; notes go to the author agent's harness session; answers, resolve,
   approve. *Demo: Sam notes two lines, fixer answers and pushes, Sam resolves and approves.* Code review, Agents, Runners.
3. **A reviewing agent first.** A team agent in a read-only sandbox reviews every change request in the project.
   *Demo: reviewer leaves two notes before anyone looks.* Agents, Sandboxing.
4. **Checks in sandboxes.** `.cowork/checks.yml`, check sandboxes, logs, failures to the agent; the host's CI shown too.
   *Demo: tests fail after fixer's push and pass after its fix.* Sandboxing, Code review.
5. **Branch rules and code owners.** Required approvals, checks, notes resolved, stale approvals, Merge when ready.
   *Demo: Merge lights up only once Sam, the code owner, approves.* Code review, Projects.
6. **CoWork-hosted git** (if the user picks A or C): a git host kind of CoWork's own; clone with a sign-in token.
   *Demo: Alex makes a repository in CoWork with no GitHub at all, and fixer's change merges into it.* Connections.
7. **Merge queue.** *Demo: CR 18 is tested on top of CR 17 and both merge in order.*
8. **Code search.** *Demo: Rosa finds every use of `refundTotal` across two repositories; fixer finds it too.* Projects.
9. **Pull requests people open on the host show as change requests** (the sync idea).

## Where it came from

- The whole-product map, area `review` (`mockups/cowork/whole-product.html`), and the collaboration research
  (`ideas/sources/collaboration-landscape.md`, sections GitHub and "Code collaboration").
- [research.md](research.md): GitHub reviews, rules, merge queue and Copilot review; GitLab; Gerrit; Graphite;
  Forgejo, Gitea, `git http-backend`; zoekt and Sourcegraph; mirroring and rate limits; agents as fixers.
- Code today: `src/CoWork.Server/Connections/GitProxy.cs`, `CredentialBroker.cs`, `src/CoWork.Runner/WorkspaceChangesReader.cs`,
  `web/src/components/canvas/ChangesView.vue`, `examples/canvas-services/forge/`, `docs/connections-github.md`.
- Related ideas: [sync with other tools](../sync-with-other-tools/README.md), [CI and deployments that post as
  themselves](../ci-and-deployments-post/README.md), [quotes and notes](../quotes-and-notes/README.md).

## History

- 2026-12-14 · prototype · clickable prototype and unknowns, from "The Future" session's map of the whole product.
