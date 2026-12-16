-- A reply to a done thread reopens it with an event (thread archive, 16 December 2026): Take reply records ThreadReopened, caused by the
-- reply, and only ThreadReopened reopens a thread. Before, the projections reopened it on the reply itself (a MessageDelivered or a
-- TaskTookReply) with no event. Those events stay as they were stored, so the projections keep the old rule for them: up to the last event
-- stored before this migration (0 on a new server). Not a projection's table: a rebuild keeps it.
CREATE TABLE log_eras (
  name TEXT PRIMARY KEY,                 -- the rule that changed
  through_position INTEGER NOT NULL      -- the last event stored under the old rule
);
INSERT INTO log_eras VALUES ('replies reopened in projections', (SELECT COALESCE(MAX(position), 0) FROM events));
