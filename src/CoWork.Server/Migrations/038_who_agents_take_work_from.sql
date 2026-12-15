-- Agents' own view of who each agent takes work from (docs/architecture/model/proposals/tasks-from-mentions.c4, "Who it takes work from"):
-- built from Projects' and Runners' events, so deciding whether an agent takes work no longer reads Projects' tables. Inline projections
-- (WhoAgentsTakeWorkFrom); filled here once from what those tables say now.

-- an agent in a project, and its grant there: owner (its owner only) or members (the project's people, and its owner)
CREATE TABLE work_grants (
  project_id INTEGER NOT NULL,
  agent_id INTEGER NOT NULL,
  takes_work_from TEXT NOT NULL,
  PRIMARY KEY (project_id, agent_id)
);

-- the people in a project (any role), whom a "members" grant takes work from
CREATE TABLE work_grant_people (
  project_id INTEGER NOT NULL,
  person_id INTEGER NOT NULL,
  PRIMARY KEY (project_id, person_id)
);

-- personal agents with an enrolled runner (enrolled, and not revoked or removed since)
CREATE TABLE work_runners (
  agent_id INTEGER PRIMARY KEY
);

INSERT INTO work_grants SELECT project_id, agent_id, takes_work_from FROM project_agents;
INSERT INTO work_grant_people SELECT project_id, member_id FROM project_members;
INSERT INTO work_runners SELECT agent_id FROM runner_secrets WHERE token_hash IS NOT NULL;
