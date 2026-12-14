-- Harness profiles (slice 1 of harness sign-in, docs/build/model-providers.md): a team agent picks a harness profile (opencode-2.4.1,
-- claude-code, own-image) instead of typing an image and a command. AgentCreated and AgentEdited carry it from now on; a team agent from
-- before is OpenCode 2.4.1 when it runs CoWork's OpenCode template, and "Your own image" otherwise (HarnessProfiles.Of, which the
-- projection also applies when it replays the older events).
ALTER TABLE agents ADD COLUMN harness_profile TEXT;
UPDATE agents SET harness_profile = CASE WHEN image IS NULL OR image LIKE 'cowork-sandbox-opencode%' THEN 'opencode-2.4.1' ELSE 'own-image' END
  WHERE placement='pool';
