-- Shared state (writing together, slice 1): a shared kind's canvas (the Document kind) is a Yjs document. Its edits are recorded in its own
-- stream, canvas-{id}, as DocumentEdited (one author's updates at a time); this is the Shared documents view built from them, inline: every
-- update recorded, merged into one Yjs state, which a document opens from and an agent reads (SharedDocuments, DocumentText).
CREATE TABLE canvas_documents (
  canvas_id INTEGER PRIMARY KEY,
  state BLOB NOT NULL,                         -- a Yjs update (v1) holding the whole document
  edits INTEGER NOT NULL,                      -- how many DocumentEdited made it
  updated_at INTEGER NOT NULL);
-- Who wrote what: the member each Yjs client in a document is, from the first DocumentEdited that carried its writing.
CREATE TABLE document_authors (
  canvas_id INTEGER NOT NULL,
  client_id INTEGER NOT NULL,
  member_id INTEGER NOT NULL,
  PRIMARY KEY (canvas_id, client_id));
-- Named versions of a document (DocumentVersionNamed): a version someone can go back to and link in the thread, with its text then.
CREATE TABLE document_versions (
  canvas_id INTEGER NOT NULL,
  number INTEGER NOT NULL,
  name TEXT NOT NULL,
  text TEXT NOT NULL,
  by_id INTEGER NOT NULL,
  at INTEGER NOT NULL,
  artifact_version INTEGER,                    -- a document from an artifact: the artifact's version it was saved as
  PRIMARY KEY (canvas_id, number));
