# CoWork's architecture model

One model of Weave CoWork, written in [LikeC4](https://likec4.dev), that every design conversation starts from. It is
organised by the bounded contexts in AGENTS.md, and you can drill from the context map into a context, then into its
parts, then into their parts. Every part names the code it comes from.

It describes CoWork **as built** (main at `1959cb1`, checked against the code on 12 December 2026). Designs that are
proposed but not built are kept apart, as planned changes in `proposals/`.

## Look at it

- **Live, while you edit:** `bunx likec4@1.61.1 start docs/architecture/model` and open the address it prints.
- **As one page** (to share, or to show in a sandboxed page tab): `docs/architecture/model/build-page.sh`, which writes
  `docs/architecture/model/dist/cowork-architecture.html`. It opens on the context map.
- **To drill in:** hover over a box and click its first small icon, "Navigate to view". The arrow at the top left goes
  back. Ctrl+K finds any view or part.

The views worth knowing:

| View | What it shows |
|------|---------------|
| CoWork: the context map | the eight contexts, the web app, CoWork tools, the harness and the outside services |
| One per context, and per part with parts | what it's made of, and what reaches it from outside |
| Contracts | only the agreed contracts: routes, hub methods, protocol records |
| Shortcuts across contexts | where a context reads or writes another's tables or calls its classes (red, dotted) |
| Where it runs | the server, a pool host with a sandbox, a person's machine |
| A reply to a team agent, A reply to a personal agent, An agent shows a page | the main flows; press Start to step through, or switch to Sequence |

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

1. Start a planned change in `proposals/<name>.c4`: `diff <id> '<title>' { add { … } remove { … } views { … } }`.
   It changes nothing in the model until it's applied. Pick it in the box at the top right of any view to see
   **As-is**, **Changes** or **To-be**; added parts show in green.
2. Talk about it on the views it changes (`bunx likec4@1.61.1 diff list docs/architecture/model` lists them). Draw
   its flows as an event model (AGENTS.md, "Designing with an event model"): each step is a command, an event, a view
   or an automation, and is named as one. Running a step inline is an optimisation, noted beside the flow, not a
   different flow.
3. When it's built, apply it in the pull request that builds it:
   `bunx likec4@1.61.1 diff apply <id> docs/architecture/model`, and check the result against the code.
