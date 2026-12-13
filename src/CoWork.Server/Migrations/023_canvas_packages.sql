-- Installing and enabling canvas packages (pluggable canvas, slice 3; docs/architecture/model/contexts/artifacts.c4). An admin installs a package
-- (CanvasPackageInstalled) or removes it (CanvasPackageRemoved), in canvas-package-{id}; a lead turns it on or off for a project
-- (CanvasPackageEnabled, CanvasPackageDisabled), in project-{id}. These are the views built from them, inline. The packages that ship with CoWork
-- (Plan, Diagram) are in the server itself, not here.

-- Canvas packages: each installed package's canvas.json, as it was installed; a removed one stays (its canvases draw, read-only)
CREATE TABLE canvas_packages (
  id TEXT PRIMARY KEY,
  version TEXT NOT NULL, title TEXT NOT NULL, publisher TEXT,
  manifest TEXT NOT NULL,                      -- canvas.json, as installed
  status TEXT NOT NULL,                        -- installed, removed
  installed_by INTEGER, installed_at INTEGER NOT NULL,
  removed_by INTEGER, removed_at INTEGER,
  position INTEGER NOT NULL);                  -- the event that installed it

-- its files, by path, content-addressed in the artifact store (the store's sweep keeps them)
CREATE TABLE canvas_package_files (
  package_id TEXT NOT NULL, path TEXT NOT NULL, sha256 TEXT NOT NULL, size INTEGER NOT NULL,
  PRIMARY KEY (package_id, path));

-- a lead's choice per project: what isn't here is the default (on for a package that ships with CoWork, off for an installed one)
CREATE TABLE project_canvas_packages (
  project_id INTEGER NOT NULL, package_id TEXT NOT NULL,
  enabled INTEGER NOT NULL, by_id INTEGER, at INTEGER NOT NULL,
  PRIMARY KEY (project_id, package_id));
