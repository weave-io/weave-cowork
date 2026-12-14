-- Actions on canvases (pluggable canvas, slice 5; docs/architecture/event-model/canvas-service-action.html). An action is a fact first: Request
-- action records CanvasActionRequested, and the Run action automation works through Actions to run: it raises an ask for one declared with
-- asks (the Ask contract: PermissionRequested, answered by PermissionGranted or PermissionDenied), and sends an allowed one to its kind once
-- (CanvasActionStarted); what the kind answers is CanvasActed or CanvasActionFailed. Each action's facts are in its own stream,
-- canvas-action-{id}, so a canvas's version stays the version of its state.

-- Actions to run, and what each came to: one row per action, unfinished until it acted or failed
CREATE TABLE canvas_actions (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  canvas_id INTEGER NOT NULL, thread_id INTEGER NOT NULL, channel_id INTEGER NOT NULL,
  kind TEXT NOT NULL, action TEXT NOT NULL,
  input TEXT,                                  -- JSON
  asks INTEGER NOT NULL,                       -- 1: it waits for whoever answers for the agent first
  state TEXT NOT NULL,                         -- requested, asking, started, acted, failed
  ask_post_id INTEGER, answer TEXT,            -- the ask, and its answer: allow, deny
  answered_by INTEGER,
  requested_by INTEGER NOT NULL, behalf INTEGER, correlation TEXT,
  requested_at INTEGER NOT NULL, started_at INTEGER, finished_at INTEGER,
  because TEXT,                                -- why it failed: denied, failed, closed, gone
  outcome TEXT);                               -- what the kind answered, in words
CREATE INDEX canvas_actions_canvas ON canvas_actions(canvas_id);
CREATE INDEX canvas_actions_unfinished ON canvas_actions(state) WHERE state IN ('requested', 'asking', 'started');
