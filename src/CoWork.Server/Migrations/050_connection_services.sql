-- Connection services (connection packages, slice 2; docs/architecture/event-model/connection-packages.html). A connection package for a service
-- with no hosted MCP server ("service": true) comes with a process of its own, which connects out like a pool: installing the package issues a
-- one-time code (ConnectionServiceCodeIssued), the service trades it for a token (ConnectionServiceEnrolled), then connects to
-- /hubs/connections (ConnectionServiceConnected, ConnectionServiceDisconnected); gone longer than the grace period, it's offline
-- (ConnectionServiceWentOffline). Its facts are in connection-service-{package}.

-- Connection services: one per service package, as the admin's list and the tool gateway read it
CREATE TABLE connection_services (
  package_id TEXT PRIMARY KEY,
  name TEXT NOT NULL,                          -- ledger-service
  host TEXT,                                   -- where it enrolled from
  code_expires INTEGER,                        -- a one-time code is waiting until then
  enrolled_at INTEGER, connected_at INTEGER, last_seen INTEGER,
  offline_since INTEGER,                       -- gone longer than the grace period
  version TEXT, protocol INTEGER,              -- what it declared when it last connected
  removed INTEGER NOT NULL DEFAULT 0);

-- its one-time code and its token, only as hashes; no event holds them
CREATE TABLE connection_service_secrets (
  package_id TEXT PRIMARY KEY,
  code_hash TEXT, token_hash TEXT);
