# Documents through connections

**Status:** prototype · **Contexts:** Projects, Artifacts, Sandboxing · **Updated:** 2026-12-03

**In one line:** a pasted link to a Google Doc, a Notion page or a GitHub issue becomes a document card that says
whose access it's read through, and agents read it live through CoWork's MCP gateway, so no token ever enters a
sandbox.

## Why

Work happens in documents and trackers outside CoWork. Agents need to read them, and people need to know whose access
an agent used and what it read.

## What it could look like

1. Rosa pastes a Google Doc link in a thread. It unfurls into a card that names the connection it's read through:
   Rosa's own, or the project's. The card lists every conversation that mentions the document.
2. researcher reads the document live. CoWork forwards the call to the document app's own MCP server with the
   connection's token, checks it against the thread, and records "who read what, as whom".
3. researcher suggests a change. Rosa sends the suggestion, as Rosa; agents don't edit outside documents.

Connections:

| Kind | Made by | Reached by | Default |
|------|---------|------------|---------|
| Project connection | A lead, with a service account or bot token | Agents in the project's threads | Read only; writes are asks |
| Personal connection | A person, with OAuth | Only threads that person started or is in, after a yes in each thread | Read only; off in guests' threads |
| Public link | Nobody | Through the sandbox's egress proxy, if the host is on the network list | Title and preview only |

## How it fits CoWork

- **An MCP gateway next to the model gateway.** Sandboxes already reach models only through CoWork. They'd reach
  outside documents the same way: the sandbox sees one MCP server, CoWork's own.
- **Projects** owns connections; **Artifacts** keeps a copy only of what the canvas shows, one per version, so notes
  point at text that can't change under them.

## New words

- **connection** (proposed): someone's access to an app where documents live.
- **document** (proposed): one object per URL, with its card and the conversations that mention it.
- **MCP gateway** (proposed).

## Unknowns

Decisions 1 to 3 of the collaboration plan:

1. **How agents read outside documents.** Live through the MCP gateway (recommended), an MCP server with a token inside
   the sandbox (secrets inside, no audit), or copies (stale).
2. **Whose access.** Project and personal connections, with the limits above (recommended), or project only.
3. **Changing outside documents.** Suggestions sent by the connection's owner (recommended), or edits after an ask.

## Where it came from

- The collaboration plan, "Documents and notes" and decisions 1–3 (`mockups/cowork/collab-plan.html`), and its
  prototype screen "Documents" (`mockups/cowork/collab.html`). Planned there as slice 4.

## History

- 2026-11-29 · prototype · in the collaboration plan and prototype.
- 2026-12-03 · moved here.
