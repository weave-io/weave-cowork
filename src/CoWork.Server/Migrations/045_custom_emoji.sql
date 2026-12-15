-- Custom emoji (ideas/everyday-conversation, slice 12): an admin adds a small image with a name (:shipit:), everyone reacts with it.
CREATE TABLE custom_emoji (
  name TEXT PRIMARY KEY,
  sha256 TEXT NOT NULL,
  type TEXT NOT NULL,
  added_by INTEGER NOT NULL,
  added_at INTEGER NOT NULL
);
