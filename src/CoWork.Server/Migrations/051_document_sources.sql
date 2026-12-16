-- Documents behind their source (writing together, slice 2): a document from outside CoWork (a repository's file on a branch), from
-- DocumentSourceOpened, SourceChanged (Note outside change), SourceBroughtIn, CommitRequested and DocumentWrittenBack in canvas-{id}.
CREATE TABLE document_sources (
  canvas_id INTEGER PRIMARY KEY,
  kind TEXT NOT NULL,                          -- repository
  connection_id INTEGER NOT NULL,
  resource TEXT NOT NULL,                      -- lumen-labs/checkout-app
  ref TEXT,                                    -- the branch it came from
  path TEXT NOT NULL,
  base_text TEXT NOT NULL,                     -- what the source held when it was last read, brought in or written (as the document writes it)
  base_rev TEXT NOT NULL,                      -- and its revision there
  outside_rev TEXT, outside_text TEXT, outside_at INTEGER,     -- a newer revision seen outside, until someone brings it in
  write_ref TEXT, pull_request TEXT, written_at INTEGER, written_commit TEXT,
  requested_by INTEGER, requested_at INTEGER); -- someone asked a lead to commit it (no standing write access)
-- Who edited a document since it was last written back to its source: the co-authors of its next commit.
CREATE TABLE document_editors (
  canvas_id INTEGER NOT NULL,
  member_id INTEGER NOT NULL,
  first_at INTEGER NOT NULL,
  PRIMARY KEY (canvas_id, member_id));
