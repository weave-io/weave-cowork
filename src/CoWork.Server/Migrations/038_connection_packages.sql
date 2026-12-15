-- Installing connection packages (connection packages, slice 1; docs/architecture/model/contexts/connections.c4). An admin installs a package
-- (ConnectionPackageInstalled) or removes it (ConnectionPackageRemoved), in connection-package-{id}. This is the view built from them, inline.
-- The packages that ship with CoWork (Linear) are in the server itself, not here.
CREATE TABLE connection_packages (
  id TEXT PRIMARY KEY,
  version TEXT NOT NULL, title TEXT NOT NULL, publisher TEXT,
  manifest TEXT NOT NULL,                      -- connection.json, as installed
  icon TEXT,                                   -- icon.svg, as installed
  status TEXT NOT NULL,                        -- installed, removed
  installed_by INTEGER, installed_at INTEGER NOT NULL,
  removed_by INTEGER, removed_at INTEGER,
  position INTEGER NOT NULL);                  -- the event that installed it
