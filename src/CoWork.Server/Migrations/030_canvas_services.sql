-- Canvas services (pluggable canvas, slice 5; docs/architecture/event-model/canvas-service-action.html). A canvas package whose kind is drawn
-- by a service comes with a process of its own, which connects out like a pool: installing the package issues a one-time code
-- (CanvasServiceCodeIssued), the service trades it for a token (CanvasServiceEnrolled), then connects to /hubs/canvas
-- (CanvasServiceConnected, CanvasServiceDisconnected); gone longer than the grace period, it's offline (CanvasServiceWentOffline). Its facts
-- are in canvas-service-{package}.

-- Canvas services: one per service package, as the admin's list and the canvas host read it
CREATE TABLE canvas_services (
  package_id TEXT PRIMARY KEY,
  name TEXT NOT NULL,                          -- forge-service
  host TEXT,                                   -- where it enrolled from
  code_expires INTEGER,                        -- a one-time code is waiting until then
  enrolled_at INTEGER, connected_at INTEGER, last_seen INTEGER,
  offline_since INTEGER,                       -- gone longer than the grace period
  version TEXT, protocol INTEGER,              -- what it declared when it last connected
  removed INTEGER NOT NULL DEFAULT 0);

-- its one-time code and its token, only as hashes; no event holds them
CREATE TABLE canvas_service_secrets (
  package_id TEXT PRIMARY KEY,
  code_hash TEXT, token_hash TEXT);

-- a version a canvas service made: by the service, not by a member
ALTER TABLE canvas_versions ADD COLUMN by_service TEXT;
ALTER TABLE canvases ADD COLUMN changed_by_service TEXT;
