-- Connections (access on demand, slice 3; docs/architecture/model/contexts/connections.c4): the company's accounts in outside services, each
-- added once by an admin and connected as the company. Views built inline from the connection-{id} streams (ConnectionAdded, ConnectionRemoved)
-- and the connection-kind-{kind} streams (ConnectionKindSetUp). Never a secret: a kind's private key is in server_secrets, encrypted.

-- What an admin set up for a connection kind before its first connection (for a git host kind: its app's id and name), never its secret
CREATE TABLE connection_kinds (
  kind TEXT PRIMARY KEY,
  settings TEXT NOT NULL,                      -- JSON
  set_up_by INTEGER, set_up_at INTEGER NOT NULL);

-- Connections: each connection, of one kind, to one of the company's accounts; a removed one keeps its row with removed_at
CREATE TABLE connections (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  kind TEXT NOT NULL,
  account TEXT NOT NULL,                       -- the company's account as the service names it (lumen-labs)
  external_id TEXT NOT NULL,                   -- the service's id for what was connected (an app's installation)
  added_by INTEGER, added_at INTEGER NOT NULL,
  removed_at INTEGER, removed_by INTEGER);
CREATE INDEX connections_kind ON connections(kind, external_id);
