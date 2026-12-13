-- Canvases on their own streams (pluggable canvas, slice 2; docs/architecture/model/contexts/artifacts.c4). A canvas is something shown beside a
-- thread, of one canvas kind, with state and versions: its facts are in its own stream, canvas-{id} (CanvasOpened, CanvasStateChanged,
-- CanvasClosed), and its version is that stream's version. These are the views built from them, inline.

-- Canvas state: per canvas, its kind, input, title, state and version, and whether it's open
CREATE TABLE canvases (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  thread_id INTEGER NOT NULL, channel_id INTEGER NOT NULL, project_id INTEGER,
  kind TEXT NOT NULL,
  key TEXT,                                    -- from the input, by the kind's key: the same key in a thread is the same canvas
  title TEXT NOT NULL,
  input TEXT NOT NULL,                         -- JSON
  state TEXT,                                  -- JSON: the latest version's
  version INTEGER NOT NULL,
  status TEXT NOT NULL DEFAULT 'open',         -- open, closed
  opened_by INTEGER NOT NULL, behalf INTEGER,
  changed_by INTEGER NOT NULL,                 -- who made the latest version
  created_at INTEGER NOT NULL, updated_at INTEGER NOT NULL);
CREATE INDEX canvases_thread ON canvases(thread_id);
CREATE INDEX canvases_key ON canvases(thread_id, kind, key);

-- who changed what in each version: the state it opened with, then each patch (an older version is the first state with the patches up to it)
CREATE TABLE canvas_versions (
  canvas_id INTEGER NOT NULL, version INTEGER NOT NULL,
  change TEXT NOT NULL,                        -- opened, changed, closed
  body TEXT,                                   -- JSON: the state it opened with, or the patch
  by_id INTEGER NOT NULL, behalf INTEGER, at INTEGER NOT NULL,
  PRIMARY KEY (canvas_id, version));

-- Canvases in a thread: every canvas a thread shows, artifacts included (from ArtifactPublished, ArtifactRedacted), and which open by themselves
-- for whoever started the thread: the canvas host opens those, from `fresh_at` (the event that made it new for them)
CREATE TABLE thread_canvases (
  id INTEGER PRIMARY KEY,
  thread_id INTEGER NOT NULL, channel_id INTEGER NOT NULL,
  kind TEXT NOT NULL, canvas_id INTEGER NOT NULL,     -- (kind, canvas_id): an artifact's id is the artifact's; any other kind's, the canvas's
  title TEXT NOT NULL, version INTEGER NOT NULL, status TEXT NOT NULL,   -- open, closed; an artifact: shown, redacted
  by_id INTEGER, opens INTEGER NOT NULL DEFAULT 0, fresh_at INTEGER,
  created_at INTEGER NOT NULL, updated_at INTEGER NOT NULL, position INTEGER NOT NULL);
CREATE UNIQUE INDEX thread_canvases_kind_id ON thread_canvases(kind, canvas_id);
CREATE INDEX thread_canvases_thread ON thread_canvases(thread_id);

-- artifacts shown before canvases had views: each is in its thread's canvases, as its latest version, and none is new for anyone
INSERT INTO thread_canvases(thread_id, channel_id, kind, canvas_id, title, version, status, by_id, opens, fresh_at, created_at, updated_at, position)
  SELECT a.thread_id, a.channel_id, 'artifact', a.id, a.title, a.version,
    CASE WHEN EXISTS (SELECT 1 FROM artifact_versions v WHERE v.artifact_id=a.id AND v.redacted=0) THEN 'shown' ELSE 'redacted' END,
    a.agent_id, 0, NULL, a.created_at, a.updated_at, COALESCE((SELECT MAX(p.position) FROM posts p WHERE p.kind='artifact' AND json_extract(p.meta,'$.artifactId')=a.id), 0)
  FROM artifacts a;

-- What each agent last read: from CoworkToolCalled for cowork_canvas_read (an async projection, CanvasReadProjection); reading records nothing new
CREATE TABLE canvas_reads (
  agent_id INTEGER NOT NULL, kind TEXT NOT NULL, canvas_id INTEGER NOT NULL,
  version INTEGER NOT NULL, at INTEGER NOT NULL,
  PRIMARY KEY (agent_id, kind, canvas_id));
