-- Reactions on posts (ideas/everyday-conversation, slice 1): who added which emoji to which post, from ReactionAdded and ReactionRemoved.
-- An agent's 👀 is the same fact, added when a mention gives it the work.
CREATE TABLE reactions (
  post_id INTEGER NOT NULL,
  member_id INTEGER NOT NULL,
  emoji TEXT NOT NULL,
  created_at INTEGER NOT NULL,
  PRIMARY KEY (post_id, emoji, member_id)
);
CREATE INDEX reactions_by_post ON reactions(post_id, created_at);
