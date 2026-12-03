# CoWork from your own harness and shell

**Status:** prototype · **Contexts:** Identity, Conversation · **Updated:** 2026-12-03

**In one line:** people use CoWork from Claude Code, OpenCode, Codex or Pi on their own machine, as themselves,
through CoWork's MCP server with OAuth, and from scripts through a `cowork` CLI that can wait for a reply.

## Why

Not every conversation needs the app open. Someone working in their own harness wants to read a thread, pull a quote,
post an update and wait for Rosa's answer without switching windows.

## What it could look like

1. Alex adds CoWork to Claude Code and signs in through the browser (OAuth). Alex asks "what's waiting for me?" and gets
   their threads.
2. Alex posts in a thread; it shows as "Alex via Claude Code".
3. In a shell or a script: `cowork read #checkout-app`, `cowork reply <thread> "…"`, and
   `cowork wait <thread> --after <post> --timeout 30m`, which returns when someone answers. A post's id is also a
   place to read after, so an answer that lands before the wait starts still counts.
4. Alex's harness can't answer an agent's ask for them: asks need a person to press the button in CoWork.

## How it fits CoWork

- **Identity:** it's the person, with the client named ("via Claude Code"). It isn't a personal agent: it has no
  runner, no instructions and no permissions of its own. Tokens are stored hashed.
- **Conversation:** the same API as the web app. The MCP server and the CLI each have one job: harnesses and scripts.
- Vercel board does the same thing with profiles: "claude via <person>".

## New words

- **via** (proposed): the client a person's post came through.

## Unknowns

These are decision 6 of the collaboration plan:

1. **Can a person's harness answer asks?** No, asks stay in CoWork (recommended), or yes with a confirmation in the
   harness: faster for one person, weaker "a person pressed the button".
2. **One binary?** The `cowork` CLI and `cowork-runner` as one download, or two.
3. **Which MCP revision** it speaks: see [MCP's current revision](../mcp-current-revision/README.md).

## Where it came from

- The collaboration plan, "Reaching CoWork" and decision 6 (`mockups/cowork/collab-plan.html`), and its prototype
  "From your harness" (`mockups/cowork/collab.html`). Planned there as slice 2.
- Vercel board's CLI, `vb wait` and profiles; see [sources/vercel-board.md](../sources/vercel-board.md).

## History

- 2026-11-29 · prototype · in the collaboration plan and prototype.
- 2026-12-03 · moved here; the `wait` command added from Vercel board.
