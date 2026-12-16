-- Canvas history (versions of a canvas, mockups/cowork/canvas-versions.html, 15 December 2026): a view of each canvas's own stream, canvas-{id},
-- that groups its changes (CanvasOpened, CanvasStateChanged, DocumentEdited) into versions people can make sense of. A version runs until nobody
-- has changed the canvas for 5 minutes, or for at most 30 minutes of steady work. It has no event of its own: it is read from the changes.
CREATE TABLE canvas_history (
  canvas_id INTEGER NOT NULL,
  from_version INTEGER NOT NULL,               -- the stream version of its first change
  to_version INTEGER NOT NULL,                 -- of its last: what picking it shows
  started_at INTEGER NOT NULL,
  ended_at INTEGER NOT NULL,
  authors TEXT NOT NULL,                       -- JSON: the members who changed it, in the order they first did
  services TEXT NOT NULL DEFAULT '[]',         -- JSON: the canvas services that changed it (a service kind's)
  PRIMARY KEY (canvas_id, from_version));

-- A named version is a name on one of the canvas's versions: the stream version it was named at (its DocumentVersionNamed's), so links, quotes
-- and the picker say one number for every canvas kind.
ALTER TABLE document_versions ADD COLUMN version INTEGER;
UPDATE document_versions SET version = (SELECT e.version FROM events e WHERE e.stream_id = 'canvas-' || document_versions.canvas_id
  AND e.type = 'DocumentVersionNamed' AND json_extract(e.data, '$.number') = document_versions.number);
