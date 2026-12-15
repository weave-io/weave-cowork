-- Agents in documents (writing together, slice 1): an agent's change is a suggestion (SuggestionMade, in canvas-{id}) people accept or reject
-- (SuggestionAccepted, SuggestionRejected), unless a person let that agent write directly in the document (DocumentWriterAllowed,
-- DocumentWriterDisallowed).
CREATE TABLE document_suggestions (
  canvas_id INTEGER NOT NULL,
  number INTEGER NOT NULL,
  by_id INTEGER NOT NULL,                      -- the agent
  behalf INTEGER,                              -- whoever it acted for in its turn
  find TEXT NOT NULL,                          -- the text it changes, quoted
  replace TEXT NOT NULL,                       -- what it becomes
  before TEXT, after TEXT,                     -- words around the quote, when the quote alone isn't one place
  note TEXT,
  status TEXT NOT NULL DEFAULT 'open',         -- open, accepted, rejected
  decided_by INTEGER, decided_at INTEGER,
  at INTEGER NOT NULL,
  PRIMARY KEY (canvas_id, number));
CREATE TABLE document_writers (
  canvas_id INTEGER NOT NULL,
  agent_id INTEGER NOT NULL,
  allowed_by INTEGER NOT NULL,
  at INTEGER NOT NULL,
  PRIMARY KEY (canvas_id, agent_id));
