# Google Docs: a connection package over two MCP servers, with a lookup

Google hosts MCP servers for Docs (`docsmcp.googleapis.com`: `read_doc`, `update_doc`) and Drive
(`drivemcp.googleapis.com`: `get_file_metadata`, `list_shared_drives`, `search_files` …). Every one of their tools names
a **file**, never the **shared drive** it's in, and a shared drive is what a lead gives a project. So this package
declares a **lookup**. A call that names a file (`documentId`, `fileId`) is placed by asking Drive first, as the company:
`drive/get_file_metadata { fileId }`, then its `sharedDriveId`. A file in no shared drive is **account-wide**. The answer
is kept for the task.

Neither server has a tool that says whom CoWork acts as, so the account comes from the sign-in itself
(`"account": { "from": "idToken" }`, with `openid email` in its scopes): CoWork's own account in the company's Google
Workspace (decision 5, 15 December 2026).

## What's checked, and what isn't yet

- **Checked** (16 December 2026, Google's published `tools/list`, read without signing in):
  - the tool names and arguments above;
  - `get_file_metadata`'s output has `sharedDriveId`, "only populated for items in shared drives";
  - `list_shared_drives` answers `{ sharedDrives, nextPageToken }`;
  - both servers accept the `drive` and `documents` scopes.
- **Not checked until a run against the real Google** (`tests/live/google-docs.mjs` with `GOOGLE=real`):
  - that a real call fills `sharedDriveId` for a file in a shared drive and leaves it out otherwise;
  - that the servers accept the OAuth token this package gets;
  - that `list_shared_drives`' items have `id` and `name`.

  If any of these turns out otherwise, change the declaration in `connection.json`:
  - `resources.sharedDrive.named[1].lookup.read` for where the shared drive is;
  - `resources.sharedDrive.list` for how the drives are listed;
  - `connect.oauth.scopes` for what to ask for.

  If Drive doesn't say a file's shared drive at all, Google becomes a connection service instead (decision 3).

## Install it

```sh
cd examples/connection-packages/google-docs && zip ../google-docs-1.0.0.zip connection.json icon.svg
```

In CoWork, as an admin:
1. **Settings → Connections → Packages → Install a package**, and pick the .zip.
2. Make an OAuth client in Google Cloud (a Web application) with CoWork's callback as its redirect URI. Connect a service shows that address.
3. **Connect a service → Google Docs**: enter the client's ID and secret, then sign in as CoWork's own account.
