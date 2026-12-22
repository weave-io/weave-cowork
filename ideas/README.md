# Ideas

What we're thinking about building in CoWork but haven't decided on yet. Each idea has its own folder, so it can
grow there: research notes, mockups and its open questions, until the user decides on it.

Planned and agreed work doesn't live here. The plan of action is `mockups/cowork/plan-of-action.html`, the sandbox
stages are in `mockups/cowork/foundations-roadmap.html`, and agreed work becomes build briefs in `docs/build/`.

## The ideas

| Idea | Status | Contexts | Came from |
|------|--------|----------|-----------|
| [Tasks: threads that agents take from a queue](tasks/README.md) | seed | Conversation, Agents, Runners | Vercel board |
| [Thread states and labels you can wait on](thread-states-and-labels/README.md) | seed | Conversation | Linear's agent sessions, Vercel board |
| [A thread's life cycle: when a thread ends, and what it frees](thread-lifecycle/README.md) | agreed (proposal B) | Conversation, Agents, Sandboxing, Runners | The user, 16 Dec 2026 |
| [Agents that start themselves](agents-that-start-themselves/README.md) | seed | Agents, Conversation | Vercel board, the collaboration plan |
| [Threads that sync with GitHub, Slack and Linear](sync-with-other-tools/README.md) | seed | Conversation, Identity | Vercel board, the collaboration plan |
| [CI and deployments that post as themselves](ci-and-deployments-post/README.md) | seed | Identity, Conversation | Vercel board |
| [Changes and reviews: a thread's work becomes a change request that people review](changes-and-reviews/README.md) | prototype | Code review (new), Connections, Sandboxing, Projects | The whole-product map, 14 Dec 2026 |
| [Automations: work that starts without a mention](automations/README.md) | built (all but slice 7) | Automations, Agents, Conversation, Identity | The whole-product map, 14 Dec 2026 |
| [CoWork from your own harness and shell](your-own-harness/README.md) | prototype | Identity, Conversation | The collaboration plan, Vercel board |
| [Quotes and notes on the canvas](quotes-and-notes/README.md) | prototype | Artifacts, Conversation | The collaboration plan |
| [Documents through connections](documents-and-connections/README.md) | prototype | Projects, Artifacts, Sandboxing | The collaboration plan |
| [Connection packages: any outside service, without changing CoWork](connection-packages/README.md) | built | Connections, Projects, Agents | The user, 14 Dec 2026 |
| [scribe and the library](scribe-and-the-library/README.md) | prototype | Agents, Artifacts | The collaboration plan |
| [Thousands of threads](thousands-of-threads/README.md) | prototype | Sandboxing, Runners | The collaboration plan |
| [CoWork's MCP server on the current revision](mcp-current-revision/README.md) | seed | Runners, Agents | The collaboration plan |
| [Everyday conversation: what a team needs to leave its chat app](everyday-conversation/README.md) | built | Conversation, Agents, Projects, Runners, Identity | The whole-product map, 14 Dec 2026 |
| [Messages that never get lost](messages-never-lost/README.md) | prototype | Conversation | The foundations plan (stage 2) |
| [Knowing who's there](knowing-whos-there/README.md) | prototype | Conversation, Voice | The foundations plan (stage 3) |
| [Apps, presence and notifications](apps-and-notifications/README.md) | prototype | Notifications (proposed), Conversation, Agents, Identity, Voice | The whole-product map, 14 Dec 2026 |
| [Calls and screens in any thread](calls-in-threads/README.md) | prototype | Voice, Agents | The foundations plan (stage 4) |
| [Calls and meetings: talk live in any thread, with agents in the room](calls-and-meetings/README.md) | prototype | Voice, Conversation, Agents, Runners, Sandboxing, Hosting | The whole-product map, 14 Dec 2026 |
| [Pools for every cloud](pools-for-every-cloud/README.md) | prototype | Sandboxing | The foundations plan |
| [Enterprise admin and compliance](enterprise-admin/README.md) | prototype | Identity, Agents, Connections, Hosting, Compliance (new) | The whole-product map, 14 Dec 2026 |
| [Harness sign-in: subscriptions and keys, safely](harness-sign-in/README.md) | agreed (slice 1) | Agents, Sandboxing, Runners | The user, 4 Dec 2026 |
| [A mention that can't reach the agent](mentions-that-cant-reach/README.md) | built | Conversation, Agents, Projects | The user, 12 Dec 2026 |
| [Agents answer only when mentioned: a thread works like a channel](agents-answer-when-mentioned/README.md) | prototype | Conversation, Agents, Runners | The user, 22 Dec 2026 |
| [Which version runs, and how its updates went](version-and-updates/README.md) | agreed | Hosting, Runners, Sandboxing | The user, 14 Dec 2026 |
| [Writing together: documents with presence and follow](writing-together/README.md) | built | Artifacts, Conversation, Connections, Agents | The user, 14 Dec 2026 |
| [Working with other organisations: guests, shared channels, enquiries](other-organisations/README.md) | prototype | Identity, Conversation, Agents, Partners (new) | The whole product's map, 14 Dec 2026 |
| [Agent mission control: running a team of agents from one place](mission-control/README.md) | prototype | Agents, Projects, Runners, Sandboxing, Connections | The whole-product map, 14 Dec 2026 |
| [Knowledge and answers: catch up, ask, and find what was decided](knowledge-and-answers/README.md) | prototype | Conversation, Agents, Artifacts, Connections, Runners | The whole-product map, 14 Dec 2026 |
| [The librarian's catalogue: filing and finding what CoWork knows, cheaply](library-catalogue/README.md) | built | Library (new), Agents, Conversation, Artifacts, Runners | The user, 16 Dec 2026 |
| [Work tracking, built in: issues, triage, cycles, goals](work-tracking/README.md) | prototype | Work (new), Agents, Conversation, Projects | The whole-product map, 14 Dec 2026 |
| [Packaged and operated: editions, installs, backups, health, hosted](packaged-and-operated/README.md) | prototype | Hosting, Sandboxing, Identity, Agents | The whole-product map, 14 Dec 2026 |
| [Settings: one page to set up agents, projects, people and the server](settings/README.md) | built | Agents, Sandboxing, Projects, Identity, Connections, Hosting | The user, 15 Dec 2026 |
| [Memory: what agents carry from one thread to the next](memory/README.md) | building (slice 1 built) | Agents, Runners, Projects, Conversation | The user, 16 Dec 2026 |
| [Side conversations: talk privately with an agent about a thread](side-conversations/README.md) | built | Conversation, Agents, Runners | The user, 16 Dec 2026 |
| [A whiteboard people and agents draw on together](whiteboard/README.md) | built | Artifacts, Agents, Conversation | GitHub Noodles (15 Dec 2026), the user, 17 Dec 2026 |

Research behind several ideas is in [`sources/`](sources/).

## How an idea moves

| Status | Means | What happens next |
|--------|-------|-------------------|
| **seed** | Written down. Nothing checked yet. | Someone fleshes it out: facts from the code and by trying things, what others do. |
| **shaping** | Being fleshed out. | Its unknowns are written as options with costs and a recommendation. |
| **prototype** | A clickable prototype exists in `mockups/cowork/`, and its unknowns are written up. | The user decides. |
| **agreed** | The user said yes, to the whole idea or a part of it (say which). | It becomes briefs and PRs, as AGENTS.md says. |
| **built** | Shipped. The idea links its PRs. | Nothing. Keep the page as the record of why. |
| **parked** | Not now. The page says why and what would bring it back. | Look again when that happens. |
| **dropped** | No. The page says why. | Nothing. Keep it so nobody proposes it again without knowing why. |

Only the user moves an idea to **agreed**, **parked** or **dropped**. Agents may add ideas as **seed**, flesh them
out, and build prototypes.

## Writing an idea

- One folder per idea, named for what it does (`tasks`, not `board-tasks` or `idea-7`), with a `README.md` from
  [`_template.md`](_template.md). Mockups for it go in `mockups/cowork/` and are linked from the page.
- Use the settled words from AGENTS.md. An idea that needs a new word lists it under "New words" as proposed. It's
  settled only once the user agrees, and then it goes into AGENTS.md.
- Say where the idea came from, with links. Ideas from other products say what that product does, not what we
  assume it does.
- Keep the index above and the page's status in step, and add a line to its History whenever it moves.
- Invented data only: Alex, Rosa, Sam, Lumen Labs, #checkout-app.
