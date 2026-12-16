# Connection packages: any outside service, without changing CoWork

**Status:** built · **Contexts:** Connections, Projects, Agents · **Updated:** 2026-12-16

**In one line:** a new outside service (Linear, Google Docs, an in-house system nobody has heard of) is added by
installing a **connection package**, a folder that declares how CoWork connects to the service, what its resources
are and how a call names one. A service with a hosted MCP server needs nothing more. A service without one gets a
**connection service**, the package's own process, which connects out to CoWork the way a pool does. The tool gateway
stays the one door: every call is checked against the task's access, writes ask whoever answers, and no credential
enters a sandbox.

## Why

Outside tools work today (access on demand, slice 4), but everything about one service is C# compiled into the server:
`Connections/LinearTool.cs`, registered in `Program.cs`. It decides what a resource is (a team), how a call names one,
whether a call writes, where "who asked" goes, and how results are filtered. That breaks AGENTS.md's extension points
("no vendor's name in the server"), and every new service means changing CoWork and releasing it.

The canvas already solved the same problem: a canvas package declares a kind, CoWork checks everything it declares,
no package code runs on the server, and a service kind brings its own process that connects out. This applies that
shape to Connections.

## What it could look like

The prototype is `mockups/cowork/connection-packages.html`; the decisions are
`mockups/cowork/connection-packages-decisions.html`.

1. **Alex (admin) installs a package.** Server menu, Connections, Packages: Linear ships with CoWork. Alex drops
   `google-docs-1.0.0.zip`; CoWork shows what it declares (reaches Google's Docs and Drive MCP servers, connects as
   Lumen Labs' CoWork account, a resource is a shared drive, which tools write) and installs it. `ledger-1.2.0.zip`, Lumen
   Labs' in-house invoicing system, has no MCP server: installing it gives a one-time code for `ledger-service`.
2. **Alex connects it**, as today: Connect a service now lists every kind the packages declare.
3. **Alex (lead) gives Checkout app some of it:** Linear's Checkout team, Google Docs' Checkout shared drive, Ledger's
   EU book, and Linear **account-wide** (its projects, documents and people: what names no team), read only.
4. **builder uses it in a thread.** It reads LUM-142 and the Refund rules doc without asking (standing access). CoWork
   looked up which shared drive the doc is in before letting the read through. builder wants to change the doc: a
   write, so it asks Rosa, who started the thread. The ask shows what it would change.
5. **A connection service at work.** builder wants to issue two credit notes in Ledger. The package marks that tool
   as always asking. Rosa allows it; ledger-service carries it out with its own credential. When ledger-service is
   offline, the call fails with a sentence that says so, and Connections shows it.

## The design

### A connection package

A folder (a `.zip` when installed) with `connection.json`, an icon and nothing else. One package declares one
connection kind. `engines: { "cowork-connections": "^1" }` says which version of the package format it needs. Packages
that ship with CoWork (Linear) sit in the server's folder like the canvas's Plan and Diagram; an admin installs others.
CoWork checks every field when the package is installed and refuses it with each problem listed.

```jsonc
{
  "id": "linear", "version": "1.0.0", "engines": { "cowork-connections": "^1" },
  "title": "Linear", "publisher": "CoWork", "summary": "Issues, projects and comments in your Linear workspace",
  "connect": {                       // how CoWork connects as the company; CoWork keeps the secret
    "oauth": { "authorize": "https://linear.app/oauth/authorize", "token": "https://api.linear.app/oauth/token",
               "scopes": "read,write", "extras": { "actor": "app", "prompt": "consent" } },
    "setupNote": "Make an OAuth application in Linear first … with {callback} as its callback URL."
  },
  "mcp": [{ "name": "linear", "url": "https://mcp.linear.app/mcp" }],
  "account": { "tool": "get_workspace", "name": "/name", "id": "/id" },
  "resources": {
    "team": {
      "one": "team", "many": "teams",
      "list": { "tool": "list_teams", "items": "/teams", "id": "/id", "name": "/name", "key": "/key" },
      "named": [
        { "arguments": ["team", "teamId", "teamKey", "teams", "teamIds"], "by": ["id", "key", "name"] },
        { "arguments": ["issueId", "parentId", "issue", "parent"], "pattern": "^([A-Z][A-Z0-9_]{0,9})-\\d+$", "by": "key" },
        { "tools": ["get_issue", "save_issue"], "arguments": ["id"], "pattern": "^([A-Z][A-Z0-9_]{0,9})-\\d+$", "by": "key" }
      ],
      "inResults": [{ "fields": ["teamId", "team"] }, { "fields": ["id", "identifier"], "pattern": "^([A-Z][A-Z0-9_]{0,9})-\\d+$", "by": "key" }]
    },
    "accountWide": { "one": "account-wide", "says": "projects, documents, initiatives, people and notifications: what names no team" }
  },
  "writes": { "from": "readOnlyHint", "unknown": "write" },
  "whoAsked": { "save_comment": "/body", "save_issue": "/description" },
  "words": {
    "save_comment": ["comment on {issueId}", "Commented on {issueId}"],
    "get_issue": ["read {id}", "Read {id}"]
  }
}
```

Every field is data CoWork's own code reads. That code is what `LinearTool.cs` does today, made general: match
arguments, match a pattern, walk a result's fields. Checked on 14 December 2026 against `mcp.linear.app`: `get_workspace`
answers `{ id, name, url }` and `list_teams` answers `{ teams: [{ id, key, name, … }] }`, so Linear's account and teams
come through its own MCP server and the GraphQL calls in `LinearTool.cs` go.

**Lookups**, for services whose calls don't name their resource. Google's Docs MCP server (`docsmcp.googleapis.com`,
checked 14 December 2026: `read_doc`, `update_doc`) and Drive's (`drivemcp.googleapis.com`: 18 tools, every one by
`fileId`) name a file, never its shared drive. The package says how to find out:

```jsonc
"named": [{ "arguments": ["documentId", "fileId"], "lookup": { "tool": "get_file_metadata", "with": "fileId", "read": "/driveId" } }]
```

The gateway makes that read itself (as the company, before the call goes out) and keeps the answer for the task. A
file outside every shared drive is **account-wide**.

### A connection service

For a service with no hosted MCP server, the package says `"service": true` and declares its **tools** itself: name,
description, input schema, the argument that names its resource (a JSON pointer, or `"lookup": "service"`), whether it
writes, where "who asked" goes, its words, and `asks: true` for tools that always ask, even with write access. Since
whoever writes the service designs its tools, each can name its resource plainly: no rules needed.

Its **connection service** is the package's own process (`ledger-service`). Like a canvas service and a pool, it
connects out to the server (`/hubs/connections`) with a token it got for a one-time code, stored only as a hash. It
speaks the **connection protocol**:

| Message | Who sends it | What it says |
|---------|--------------|--------------|
| `Declare` | service | the protocol version it speaks, and its installed package's `connection.json` exactly |
| `Account`, `Reach` | CoWork asks | the account it acts as; its resources (id, name, key) |
| `Place` | CoWork asks | for a tool declared `"lookup": "service"`: which resources this call touches |
| `Call` | CoWork asks | a call the gateway allowed: the tool, its arguments with who asked already added, the task, and who asked |
| result | service | the answer, each item tagged with its resource, so the gateway leaves out what the task can't read |

The service holds its own credential for the system it reaches, as `forge-service` does; CoWork never sees it, and the
sandbox never does either.

### What stays the same

The tool gateway (`/connections/{connection}/mcp`) is still the only door from a sandbox. Access per task, standing
access, the ask, the credential broker and `OutsideToolCalled` don't change. A package changes only how the gateway learns
what a call touches, and where the call goes: a hosted MCP server, or a connection service.

## How it fits CoWork

- **Connections** owns packages, kinds and services. The MCP kind becomes "a package kind over MCP"; `LinearTool.cs`
  and `IToolSpecifics` go, replaced by the Linear package that ships with CoWork.
- **Projects**: a lead picks resources as today, plus a connection's **account-wide** resource. "Agents may write"
  works per row as today.
- **Agents**: the ask is today's access ask, with the package's words.
- Git hosts stay built in (the git proxy speaks git, not MCP). Making them packages is not in this.
- Events in from a service (a Linear issue assigned to an agent becomes a thread) is
  [sync with other tools](../sync-with-other-tools/README.md); the protocol leaves room for it but doesn't carry it.

## Decided

The user took all eight recommendations on `mockups/cowork/connection-packages-decisions.html` (15 December 2026): a
package, and a connection service when there's no hosted MCP server; Linear becomes a package that ships with CoWork; a
lookup the package declares for calls that don't name their resource; an account-wide resource a lead grants; a CoWork
account in the company's Google Workspace; a connection service keeps its own credential; no events in from a service
yet; and the words below, now in AGENTS.md. The build goes in two slices: packages (with Linear moved into one, and the
account-wide resource), then connection services. Its first step checks the two untried Google facts.

## New words

Settled 15 December 2026, in AGENTS.md.

- **connection package**: an installable folder that declares one connection kind.
- **connection service**: a connection package's own process, for a service with no hosted MCP server;
  it connects out like a pool. Never "connector" or "provider".
- **connection protocol**: what a connection service speaks to CoWork.
- **account-wide**: the resource that stands for everything in a connection's account that names no other
  resource (Linear's projects and documents; Google files outside shared drives). Not "workspace", which is a thread's.

## The unknowns, as they were put

See `mockups/cowork/connection-packages-decisions.html` for the options, costs and recommendations.

1. **How a new service is added:** a declarative package, a connection service, or both (recommended).
2. **Linear's specifics:** move them into a package that ships with CoWork (recommended), or keep them built in.
3. **Calls that don't name their resource** (Google, by file id): a lookup the package declares (recommended), only
   through a connection service, or the whole account as one resource.
4. **What names no resource** (Linear's projects, documents, people): an account-wide resource a lead grants
   (recommended), let reads through as today, or refuse them.
5. **Acting as the company in Google:** a CoWork account in the company's Google Workspace (recommended), a service
   account added to shared drives (untested with Google's MCP servers), or people's own Google logins.
6. **A connection service's credential:** the service keeps it (recommended), or CoWork keeps it and hands a
   short-lived one with each call.
7. **Events in from a service:** not in this (recommended), or in the protocol now.
8. **The new words** above.

## Where it came from

- The user, 14 December 2026: a proposal for an extensible protocol for outside services (Linear, Google Docs, and
  services nobody knows about yet).
- The canvas packages and services (`docs/architecture/event-model/canvas-service-action.html`) and the pool
  protocol (`src/CoWork.Contracts/Protocol.cs`), as precedents.
- [Documents through connections](../documents-and-connections/README.md) (Google Docs, personal or company
  connections).

## History

- 2026-12-14 · prototype · design, prototype and decisions page; planned change `proposals/connection-packages.c4`,
  board `docs/architecture/event-model/connection-packages.html`.
- 2026-12-15 · agreed · every recommendation; the words settled in AGENTS.md.
- 2026-12-15 · agreed · slice 1 built, but lookups: Linear is a connection package that ships with CoWork (#161), an admin installs
  and removes packages in Connections → Packages (#163), and each tool connection has an account-wide resource a lead grants. Lookups
  (and a package over several MCP servers) wait on the two Google facts, which need a Google account nobody has given this build yet.
- 2026-12-16 · agreed · slice 2 built: a connection service enrols with a one-time code, connects out to /hubs/connections and
  answers Account and Reach (#207), and the tool gateway sends a service's tools through it, with tools that always ask and results
  filtered by resource (#211); the example is examples/connection-services/ledger. Lookups still wait on the Google facts.
- 2026-12-16 · built · lookups and packages over several MCP servers, with the Google Docs example package
  (examples/connection-packages/google-docs) and a stand-in for Google's Drive and Docs MCP servers. The planned change is applied and
  its file removed. Unverified until a run against the real Google (tests/live/google-docs.mjs, GOOGLE=real): that get_file_metadata
  fills sharedDriveId for a file in a shared drive (its published schema says so), and that Google's MCP servers take the OAuth token.
