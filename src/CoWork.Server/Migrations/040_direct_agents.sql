-- Direct messages with agents (ideas/everyday-conversation, slice 7): in a direct or group message, a personal agent takes work only from
-- its owner and the people its owner let in, per conversation (DirectAgentAllowed).
CREATE TABLE direct_allowed (
  channel_id INTEGER NOT NULL,
  agent_id INTEGER NOT NULL,
  person_id INTEGER NOT NULL,
  allowed_by INTEGER NOT NULL,
  PRIMARY KEY (channel_id, agent_id, person_id)
);
