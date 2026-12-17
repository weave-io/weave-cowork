-- Agents on the whiteboard (whiteboard slice 2): each agent's Draw is one step (DocumentEdited with its step: its id, what it did, and each
-- part's fields before and after), which anyone who sees the thread takes back as a whole (Undo an agent's change: DocumentEdited by that
-- person, the step undone) or puts back (redone).
CREATE TABLE whiteboard_steps (
  canvas_id INTEGER NOT NULL,
  step TEXT NOT NULL,                          -- its id, like st-4f2c9e1a
  agent_id INTEGER NOT NULL,                   -- the agent that drew it
  behalf INTEGER,                              -- whoever it acted for in its turn
  summary TEXT NOT NULL,                       -- what it did, in words: made a section "What support hears", moved 3 stickies
  parts TEXT NOT NULL,                         -- JSON: [{ id, before, after }], the fields that changed
  at INTEGER NOT NULL,
  undone_by INTEGER, undone_at INTEGER,        -- taken back, by whom and when (cleared when it's put back)
  PRIMARY KEY (canvas_id, step));
