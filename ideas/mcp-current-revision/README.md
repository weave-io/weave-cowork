# CoWork's MCP server on the current revision

**Status:** seed · **Contexts:** Runners, Agents · **Updated:** 2026-12-03

**In one line:** move CoWork's `/mcp` to MCP's 2026-07-28 revision while keeping the older one working, and show
asks and artifact previews inside other hosts through MCP Apps.

## Why

CoWork's `/mcp` speaks the 2025-06-18 revision. The 2026-07-28 revision has a stateless core, server discovery,
client ID metadata documents instead of dynamic registration, one stream for subscriptions, and asks as "input
required" retries. Harnesses lag behind revisions, and Claude Code's channels refuse the new one, so both have to
work for a while.

MCP Apps (stable since January 2026) let a tool point at a page the host shows in a sandboxed frame, so an approval
card or an artifact preview could show inside Claude, VS Code and others, not only in CoWork.

## How it fits CoWork

- The runner's MCP server and the one [your own harness](../your-own-harness/README.md) would use are the same.
  This idea is the ground for that one.
- **Asks:** an MCP App could show an ask's card in another host, but only the person who answers for the agent may
  press it, as in CoWork.

## Unknowns

1. **Both revisions at once, or the new one only behind a flag?** Recommend both, chosen by what the client asks for.
2. **Asks in other hosts.** Show the card read-only with a link to CoWork, or let it be answered there.
3. **Copilot CLI over ACP** drops MCP servers a client passes in `--acp` mode and doesn't save OAuth tokens: pass
   CoWork's tools with header tokens, and live-check it.

## Where it came from

- The collaboration plan, "Protocols, late 2026" (`mockups/cowork/collab-plan.html`).

## History

- 2026-12-03 · seed · written down from the collaboration plan's protocol notes.
