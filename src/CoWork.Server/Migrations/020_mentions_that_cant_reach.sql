-- A mention that can't reach the agent (decided 12 December 2026, ideas/mentions-that-cant-reach): only whoever asked is told, in a private
-- line under their post, and whoever can fix it gets a request in their inbox. Both are read from WorkRefused and MentionUnreachable by an
-- async projection (RefusalProjection); the facts themselves don't change.

-- one row per refusal: why, for whom, and whether someone has fixed it since
CREATE TABLE refusals (
  position INTEGER PRIMARY KEY,                -- the WorkRefused or MentionUnreachable event; a request's and a private line's id
  reason TEXT NOT NULL,                        -- owner, members (the grant that refused); project, channel, runner (why it couldn't reach it)
  agent_id INTEGER NOT NULL, asker_id INTEGER NOT NULL, post_id INTEGER NOT NULL, channel_id INTEGER NOT NULL, project_id INTEGER,
  occurred_at INTEGER NOT NULL,
  fixed_by INTEGER, fixed_at INTEGER,          -- who did what the request asks for (by any route), and when
  closed INTEGER NOT NULL DEFAULT 0            -- whoever asked closed their private line
);
CREATE INDEX refusals_asker ON refusals(asker_id, channel_id);
CREATE INDEX refusals_open ON refusals(reason, fixed_by);
CREATE TABLE refusal_dismissals (person_id INTEGER NOT NULL, refusal INTEGER NOT NULL, PRIMARY KEY (person_id, refusal));       -- "Not now"
CREATE TABLE refusal_settings (key TEXT PRIMARY KEY, value INTEGER NOT NULL);       -- baseline: the position of RequestsBaselineSet

-- refusals already stored were read as notices by the agent, in a thread opened for them: they leave everyone's view (what a rebuild of the
-- inline projections now gives too). A thread that held nothing else, with no agent in it, was only opened for them and goes with them.
DELETE FROM posts WHERE kind = 'notice' AND id IN (SELECT json_extract(data, '$.postId') FROM events WHERE type IN ('WorkRefused', 'MentionUnreachable'));
DELETE FROM threads WHERE root_id IN (SELECT CAST(substr(stream_id, 8) AS INTEGER) FROM events WHERE type IN ('WorkRefused', 'MentionUnreachable') AND stream_id LIKE 'thread-%')
  AND root_id NOT IN (SELECT thread_id FROM thread_agents)
  AND root_id NOT IN (SELECT thread_id FROM posts WHERE thread_id IS NOT NULL);
