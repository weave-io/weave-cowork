-- Files with a message (ideas/everyday-conversation, slice 10): uploaded by a person into a channel (FileUploaded), then sent with one post
-- (MessagePosted's files). The bytes are in the store artifacts use (content-addressed, 25 MB each); an agent the post goes to gets each file
-- in its workspace, under attachments/.
CREATE TABLE files (
  id TEXT PRIMARY KEY,
  uploader_id INTEGER NOT NULL,
  channel_id INTEGER NOT NULL,
  name TEXT NOT NULL,
  size INTEGER NOT NULL,
  type TEXT NOT NULL,
  sha256 TEXT NOT NULL,
  post_id INTEGER,
  created_at INTEGER NOT NULL
);
CREATE INDEX files_by_post ON files(post_id);
