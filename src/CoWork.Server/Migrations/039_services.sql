-- Services (Identity, ideas/automations slice 5): a caller that is neither a person nor an agent, such as checkout-app CI, known by an OIDC
-- issuer and the claims to match. It may post in the channels an admin names, and nothing else. Its facts are in `service-{id}`:
-- ServiceAdded, ServiceChanged, ServiceRemoved and ServiceRefused; its posts are ordinary MessagePosted events with the service as the author.
--
-- A post's author_id references members(id) (foreign keys are on), so a service has a row in members of kind 'service', with a handle no
-- person or agent can have ("service:{id}"). It is never a member: Q.MemberSelect leaves it out, so member lists, mentions, channel and
-- project membership and grants never see it. What it is lives here.
CREATE TABLE services (
  member_id INTEGER PRIMARY KEY REFERENCES members(id),
  name TEXT NOT NULL,
  preset TEXT NOT NULL,                      -- which issuer preset it was made from (service-presets.json); data, not code
  issuer TEXT NOT NULL,                      -- the OIDC issuer whose tokens it trusts
  audience TEXT NOT NULL,                    -- the aud a token must carry: this server's own address
  claims TEXT NOT NULL,                      -- JSON: the values to match, of repository, ref, workflow, environment and sub
  added_by INTEGER, added_at INTEGER NOT NULL,
  removed INTEGER NOT NULL DEFAULT 0);
CREATE INDEX services_issuer ON services(issuer, removed);

-- the channels an admin named for it: where it may post
CREATE TABLE service_channels (
  service_id INTEGER NOT NULL REFERENCES services(member_id),
  channel_id INTEGER NOT NULL,
  PRIMARY KEY (service_id, channel_id));

-- Recent sign-ins: each post it made (MessagePosted with a service author) and each refusal (ServiceRefused), newest first. Never the token.
CREATE TABLE service_sign_ins (
  position INTEGER PRIMARY KEY,              -- the event's
  service_id INTEGER NOT NULL,
  at INTEGER NOT NULL,
  ok INTEGER NOT NULL,
  channel_id INTEGER,
  post_id INTEGER,
  reason TEXT,                               -- a refusal's
  detail TEXT);                              -- JSON: the run, ref and workflow the token said, as shown
CREATE INDEX service_sign_ins_service ON service_sign_ins(service_id, position);
