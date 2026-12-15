-- Automations' schedules and approvals (ideas/automations, slice 3). A schedule's clock reads when an automation was turned on and when it was
-- last due (ScheduleDue in automation-{id}); a due time is a to-do item with no post, so the to-do's items are found by the event that made
-- them. An approval step's card is a post of kind 'approval' in the run's thread (an ask's look, the automation asking).
ALTER TABLE automations ADD COLUMN on_at INTEGER;
ALTER TABLE automations ADD COLUMN last_due INTEGER;
-- the to-do again, with post_id optional (a schedule's item has none), keeping what it holds
CREATE TABLE automation_todo_new (
  automation_id INTEGER NOT NULL,
  post_id INTEGER,                           -- the post that matched; none for a schedule's due time
  position INTEGER NOT NULL,                 -- the event that put it here (MessagePosted, ScheduleDue)
  channel_id INTEGER NOT NULL,
  author_id INTEGER,
  key TEXT,
  skip TEXT,
  PRIMARY KEY (automation_id, position));
INSERT INTO automation_todo_new SELECT automation_id, post_id, position, channel_id, author_id, key, skip FROM automation_todo;
DROP TABLE automation_todo;
ALTER TABLE automation_todo_new RENAME TO automation_todo;
