-- Automations (ideas/automations, slice 1): work that starts without a mention. A lead's automation is the event model's automation, made on
-- screen: its trigger and conditions fill its to-do, and its steps are the commands it sends. Its facts are in `automation-{id}`
-- (AutomationSaved, a new version each time, AutomationTurnedOn, AutomationTurnedOff); each run's in `run-{automation}-{n}` (RunStarted,
-- StepSent, StepDone or StepFailed, RunFinished or RunFailed).
--
-- What an automation posts (an instruction for an agent, fixed text) has the automation as its author, and a post's author_id references
-- members(id), so an automation has a row in members of kind 'automation', with a handle no person or agent can have ("automation:{id}"), as
-- a service does (039_services.sql). It is never a member: Q.MemberSelect leaves it out. What it is lives here.
CREATE TABLE automations (
  member_id INTEGER PRIMARY KEY REFERENCES members(id),
  project_id INTEGER NOT NULL,
  name TEXT NOT NULL,
  version INTEGER NOT NULL,                  -- its latest version; a run keeps the version it started with
  state TEXT NOT NULL DEFAULT 'off',         -- off | on
  definition TEXT NOT NULL,                  -- JSON of the latest version: trigger, steps, whoAnswers
  channel_id INTEGER,                        -- the channel its trigger watches (a post in a channel of the project)
  made_by INTEGER NOT NULL, made_at INTEGER NOT NULL,
  saved_by INTEGER NOT NULL, saved_at INTEGER NOT NULL,
  runs INTEGER NOT NULL DEFAULT 0);          -- runs started, so the next is runs + 1
CREATE INDEX automations_project ON automations(project_id);
CREATE INDEX automations_channel ON automations(channel_id, state);

-- every version as it was saved: a run reads the version it started with
CREATE TABLE automation_versions (
  automation_id INTEGER NOT NULL,
  version INTEGER NOT NULL,
  definition TEXT NOT NULL,
  saved_by INTEGER NOT NULL, saved_at INTEGER NOT NULL,
  PRIMARY KEY (automation_id, version));

-- Automation to-do: each post that matches an automation that is on (its trigger and conditions) and that no run has taken yet. Filled from
-- MessagePosted, emptied by RunStarted. Start runs works through it.
CREATE TABLE automation_todo (
  automation_id INTEGER NOT NULL,
  post_id INTEGER NOT NULL,
  position INTEGER NOT NULL,                 -- the MessagePosted event's
  channel_id INTEGER NOT NULL,
  author_id INTEGER,
  PRIMARY KEY (automation_id, post_id));

-- Run states: each run, where it stands, and each of its steps
CREATE TABLE automation_runs (
  automation_id INTEGER NOT NULL,
  n INTEGER NOT NULL,
  version INTEGER NOT NULL,
  state TEXT NOT NULL,                       -- running | finished | failed
  post_id INTEGER,                           -- the post that triggered it
  thread_id INTEGER,                         -- the thread its steps work in (the trigger post's)
  for_id INTEGER,                            -- who answers for it: its agents' asks go to them
  answers TEXT NOT NULL,                     -- how that person was chosen: person (named) | leads
  started_at INTEGER NOT NULL, ended_at INTEGER,
  why TEXT,                                  -- a failed run's: what its failed step said
  PRIMARY KEY (automation_id, n));
CREATE INDEX automation_runs_thread ON automation_runs(thread_id);
CREATE INDEX automation_runs_state ON automation_runs(state);

CREATE TABLE automation_run_steps (
  automation_id INTEGER NOT NULL,
  n INTEGER NOT NULL,
  k INTEGER NOT NULL,                        -- 1, 2, …: the step in the run's version
  kind TEXT NOT NULL,                        -- giveWork
  state TEXT NOT NULL,                       -- sent | done | failed
  post_id INTEGER,                           -- Give work: the post the step gave as the work (the automation's instruction)
  agent_id INTEGER,
  why TEXT,                                  -- a failed step's: the refusal
  at INTEGER NOT NULL,
  PRIMARY KEY (automation_id, n, k));
