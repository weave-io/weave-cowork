# Ledger: a connection service, and how to write one

Ledger is Lumen Labs' own invoicing system (invented for this example). It has no MCP server, so a **connection package**
alone can't reach it. The package comes with a process of its own, a **connection service**, which carries out the
package's tools with its own credential for Ledger. That credential never reaches CoWork or a sandbox.

CoWork stays the one door. Every call an agent makes goes through CoWork's tool gateway. The gateway checks the task's
access to the book the call touches, and asks whoever answers for the agent when there's no access. Writes ask, and a
tool declared with `asks` (here `issue_credit_note`) asks even where agents may write. The gateway adds who asked to the
call before ledger-service gets it, and leaves out of the answer any item in a book the task can't read.

```
ledger/
  package/              the connection package an admin installs (zip this folder)
    connection.json     "service": true, the resource (a book) and the tools: arguments, which names the book, writes, asks, who asked, words
    icon.svg
  service.mjs           ledger-service: the connection service (Node, @microsoft/signalr)
  stub-ledger.mjs       a stub Ledger to try it against: books EU and US, and a few invoices
  package.json
```

## Try it

```sh
cd examples/connection-services/ledger && bun install
node stub-ledger.mjs                                   # Ledger, on 127.0.0.1:5891
(cd package && zip -r ../ledger-1.2.0.zip .)           # the package, to install
```

1. In CoWork, as an admin: **Settings → Connections → Packages → Install a package**, and pick `ledger-1.2.0.zip`.
   Installing gives a one-time code for ledger-service.
2. Start the service with it: `node service.mjs --server http://localhost:5880 --code ABCD-1234`. It trades the code for a
   token (kept in `.ledger-service/`), connects, and Packages says **ledger-service online**.
3. **Connections → Connect a service → Ledger**. There's nothing to enter: CoWork asks ledger-service which account it
   acts as and which books it reaches.
4. A lead gives a project a book (Project settings → Tools), and its agents use Ledger's tools like any other.

## The connection protocol

ledger-service connects out to `/hubs/connections` with its token and declares itself: the protocol version it speaks
and its package's `connection.json`, which must be the one the admin installed. Then CoWork asks, and it answers:

| CoWork asks | It answers |
|-------------|------------|
| `Account` | the account it acts as: `{ name, id }` |
| `Reach` | the resources it reaches: `{ resources: [{ id, name, key }] }` |
| `Place { tool, arguments }` | for a tool declared `"resource": { "lookup": "service" }`: `{ resources: [id] }` |
| `Call { tool, arguments, task, agent, onBehalfOf }` | `{ ok, text, items }`: each item has a `resource`, so CoWork leaves out what the task can't read |

Events in from a service (an invoice assigned to an agent) aren't in version 1.
