# CoWork's architecture model

One model of Weave CoWork, written in [LikeC4](https://likec4.dev), that every design conversation starts from. It is
organised by the bounded contexts in AGENTS.md, and you can drill from the context map into a context, then into its
parts, then into their parts. Every part names the code it comes from.

It describes CoWork **as built**: every pull request that changes the architecture changes the model with it. The
last check of the whole model against the code was on 12 December 2026 (main at `1959cb1`). Designs that are proposed
but not built are kept apart, as planned changes in `proposals/`, each with its board in `docs/architecture/event-model/`.

## Look at it

- **Live, while you edit:** `bunx likec4@1.61.1 start docs/architecture/model` and open the address it prints.
- **As one page** (to share, or to show in a sandboxed page tab): `docs/architecture/model/build-page.sh`, which writes
  `docs/architecture/model/dist/cowork-architecture.html`. It opens on the context map.
- **To drill in:** hover over a box and click its first small icon, "Navigate to view". The arrow at the top left goes
  back. Ctrl+K finds any view or part.

The views worth knowing:

| View | What it shows |
|------|---------------|
| CoWork: the context map | the nine contexts, the web app, CoWork tools, the harness and the outside services |
| One per context, and per part with parts | what it's made of, and what reaches it from outside |
| Contracts | only the agreed contracts: routes, hub methods, protocol records |
| Shortcuts across contexts | where a context reads or writes another's tables or calls its classes (red, dotted) |
| Where it runs | the server, a pool host with a sandbox, a person's machine |
| A reply to a team agent, A reply to a personal agent, An agent shows a page | the main flows; press Start to step through, or switch to Sequence |
| Pluggable canvas: the parts, the contracts, commands, views and automations | the canvas kinds, packages and services; flows: a frame kind (researcher opens a plan), a service kind (researcher merges a pull request through forge-service) |
| Tasks: who decides what; A mention becomes a task, A mention the agent refuses, A later mention in the thread | Conversation checks the channel (the mention policy), Agents decides the task (Give work, Take reply, Task states), Runners sends the prompt (Delivery) |

## Files

| File | What's in it |
|------|--------------|
| `specification.c4` | the kinds: context, part, store, harness, external; `contract` and `crossing` relationships |
| `cowork.c4` | the system, people, outside services, the web app, CoWork tools, the event store |
| `contexts/*.c4` | one file per bounded context: its parts, and the relationships it starts |
| `crossings.c4` | the shortcuts across contexts, each a known gap |
| `deployment.c4` | where each part runs |
| `views.c4` | the views and the flows |
| `proposals/*.c4` | designs not yet built, each a `diff` (a planned change) |

## Changing it

- **A pull request that changes the architecture changes the model in the same pull request**: a new part, a new route
  or hub method, a part moving between contexts, a new shortcut or one removed.
- **Name things with the settled words** (AGENTS.md). Each description names the file, class or method it comes from,
  so a reader can check it. A word that isn't settled yet is used as a plain description and asked about.
- **Contracts** (`-[contract]->`) carry a `technology` (route, hub, protocol) and a `description` (the messages).
- **Shortcuts** (`-[crossing]->`) record what the code does today, not what we want. Fixing one, or agreeing to keep
  it, removes its line from `crossings.c4`.
- **Check it:** `bunx likec4@1.61.1 validate docs/architecture/model`. CI runs the same check.

## Designing something new

A design is two things that go together: a **planned change** here (which parts, contracts and flows change) and a
**board** in `docs/architecture/event-model/` (which commands, events, views and automations, drawn as an event model).
Each names the other: the diff's header comment names its board, and the board names its diff.

1. Start a planned change in `proposals/<name>.c4`: `diff <id> '<title>' { add { … } remove { … } views { … } }`.
   It changes nothing in the model until it's applied. Pick it in the box at the top right of any view to see
   **As-is**, **Changes** or **To-be**; added parts show in green.
2. Mark each new part with its kind from the event model (AGENTS.md, "Designing with an event model"), as well as
   `#proposed`:
   - `#command` for something that decides and produces events (Give work);
   - `#projection` for a view (Task states); LikeC4 reserves the word `view`;
   - `#automation` for something that works through a view and sends commands (Task state machine).

   Events aren't parts. They are the labels of relationships into `cowork.events`, with their exact names
   (`cowork.agents.tasks.giveWork -> cowork.events 'TaskAccepted, WorkRefused'`).
3. Draw its flows as dynamic views, and talk about it on the views it changes
   (`bunx likec4@1.61.1 diff list docs/architecture/model` lists them). Each step names the command, event, view or
   automation it is. Running a step inline is an optimisation, noted beside the flow, not a different flow.
4. Draw its board (`docs/architecture/event-model/README.md`), with the tensions it resolves.
5. When it's built, apply it in the pull request that builds it:
   `bunx likec4@1.61.1 diff apply <id> docs/architecture/model`, and check the result against the code. The same pull
   request changes the board from planned to built. A design built in slices is applied part by part, each in the pull
   request that builds it. When nothing is left in a diff, its flows and static views move to `views.c4` (without
   "proposed" in their titles) and its file is deleted; its board says built. `pluggable-canvas.c4` went that way on
   14 December 2026, `tasks-from-mentions.c4` on 15 December 2026, `side-conversations.c4` on 16 December 2026.

What catches people out:

- **A diff's `views {}` takes only dynamic views.** A static view (the parts a proposal adds, say) goes in a top-level
  `views {}` in the same file. It may use the diff's parts, and it shows them in **To-be**.
- **A `remove` line must match the relationship exactly:** source, kind (`-[crossing]->`), target and title. One that
  doesn't is an error ("No relation matches … The model may have changed since the diff was written"). After a change
  to the model, check that `diff list` still counts what you meant to remove.
- **`validate` prints "Sequence view does not support nested actors"** six times on main. It's a warning about the
  sequence layout of the flows, not an error.
