-- Hosting (ideas/version-and-updates, docs/architecture/event-model/version-and-updates.html): which version this installation runs, and what its
-- updater did. Its facts are in the stream `hosting`: ServerVersionChanged (Start server), and the updater's reports: UpdaterSetUp,
-- NewerVersionsSeen, UpdateStarted, ServerUpdated and UpdateFailed.

-- what Updates and Update trouble read: one row
CREATE TABLE hosting (
  id INTEGER PRIMARY KEY CHECK (id = 1),
  version_commit TEXT, version_date INTEGER, running_since INTEGER,          -- the last ServerVersionChanged
  updater TEXT, machine TEXT, follows TEXT, every_minutes INTEGER,           -- the last UpdaterSetUp
  automatic INTEGER, turn_on_command TEXT, logs_command TEXT,
  behind INTEGER, passed INTEGER, newest TEXT, main_seen_at INTEGER,         -- the last NewerVersionsSeen
  failing_since INTEGER, tries INTEGER NOT NULL DEFAULT 0);                  -- UpdateFailed since the last ServerUpdated or ServerVersionChanged

-- each update: from an UpdateStarted (or an UpdateFailed whose start was undone by going back) to how it ended
CREATE TABLE hosting_updates (
  id INTEGER PRIMARY KEY,                     -- the position of the event that began it
  from_commit TEXT, to_commit TEXT,
  outcome TEXT,                               -- null while it runs; updated or failed
  step TEXT, output TEXT, went_back INTEGER, healthy INTEGER,
  started_at INTEGER, ended_at INTEGER, took INTEGER);
CREATE INDEX hosting_updates_open ON hosting_updates(outcome, to_commit);

-- when the updater last reported, whatever it said. No event holds it: a report that changes nothing records nothing, and this is only when
-- it was heard from.
CREATE TABLE updater_heard (id INTEGER PRIMARY KEY CHECK (id = 1), at INTEGER NOT NULL);
