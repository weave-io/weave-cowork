-- Draft replies (Conversation; side conversations, slice 5): what an agent drafts with cowork_draft_reply in a side conversation, for the
-- person's reply box in the thread it's about. The view of ReplyDrafted, in the person's own stream (person-{id}); only that person reads it.
-- Every draft is kept, newest last: the side conversation shows each as a card, and the person puts whichever they choose in their reply box.
-- No draft was made before, so it starts empty.
CREATE TABLE reply_drafts (
  id TEXT PRIMARY KEY,                         -- draft-…
  person_id INTEGER NOT NULL,                  -- whose reply box it's for: the person who started the side conversation
  agent_id INTEGER NOT NULL,                   -- who drafted it
  thread_id INTEGER NOT NULL,                  -- the thread it's a reply for (the one the side conversation is about)
  side_thread_id INTEGER NOT NULL,             -- the side conversation it was drafted in
  turn TEXT,                                   -- the agent's turn there, so the card sits under what it said in that turn
  text TEXT NOT NULL,
  created_at INTEGER NOT NULL);
CREATE INDEX reply_drafts_person_thread ON reply_drafts(person_id, thread_id);
CREATE INDEX reply_drafts_person_side ON reply_drafts(person_id, side_thread_id);
