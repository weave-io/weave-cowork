-- The Shared documents view as a snapshot and a tail, as y-leveldb and Automerge keep a document: a DocumentEdited appends its updates here
-- instead of merging them into canvas_documents.state, so recording a batch costs the batch's size, not the document's. The tail is folded into
-- the snapshot (and emptied) once it holds more than SharedDocuments.FoldAfter updates or more bytes than the snapshot. A document's state is the
-- snapshot with its tail merged in (SharedDocuments.State); canvas_documents.edits and updated_at now move when a tail is folded.
CREATE TABLE document_updates (
  canvas_id INTEGER NOT NULL,
  version INTEGER NOT NULL,                    -- the DocumentEdited's version in canvas-{id}
  n INTEGER NOT NULL,                          -- its place among that event's updates
  data BLOB NOT NULL,                          -- one Yjs update (v1)
  PRIMARY KEY (canvas_id, version, n));
-- The version in canvas-{id} of the last DocumentEdited folded into the snapshot: the state at a version from here on is the snapshot and the
-- tail's updates up to it.
ALTER TABLE canvas_documents ADD COLUMN folded_through INTEGER NOT NULL DEFAULT 0;
-- Until now every DocumentEdited was merged into the snapshot at once: it holds everything up to its canvas's version.
UPDATE canvas_documents SET folded_through = COALESCE((SELECT version FROM canvases WHERE canvases.id = canvas_documents.canvas_id), 0);
