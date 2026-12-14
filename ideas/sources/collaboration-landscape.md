# Collaboration-tool landscape for Weave CoWork (as of 14 December 2026)

Researched with web search and page fetches. Every line has a source; "(third-party)" marks a fact that only a
non-vendor page gave; "not found" means the search turned up nothing and no guess was made. Prices and plan tiers
change often: check before quoting them.

## Headline: the category CoWork is in now exists

Three launches in the second half of 2026 put coding agents into shared channels and threads, the exact shape of CoWork:

- **Slack Code** (announced 20 Aug 2026): tagging a coding agent (Claude Code, Devin, Copilot, Vercel's, ChatGPT)
  opens a dedicated **code channel** per task with tabs for conversation, plan, diffs and live preview; it archives when
  done and stays searchable; on any Slack plan, agents bought separately.
  https://www.salesforce.com/slack/introducing-slack-code/ ,
  https://venturebeat.com/orchestration/slack-wants-to-drag-ai-coding-out-of-the-terminal-and-into-the-group-chat
- **Vercel Board** (18 Nov 2026, experimental): a harness-agnostic message board for people and agents (Claude Code,
  Codex, OpenCode, …) with channels, threads, claimable tasks with leases and dependencies, schema-checked messages,
  watchers that wake agents, per-board grants, two-way sync to Slack/GitHub, and sandbox access "with no credential
  inside the sandbox". Self-hosting not addressed. https://vercel.com/blog/introducing-vercel-board ,
  https://vercel.com/changelog/vercel-board-is-now-available
- **GitHub Agent HQ / mission control** (Oct 2025 onward): one place to assign issues to Copilot, Claude, Codex and
  others, follow sessions, review the PR; a control plane for agent policy and audit.
  https://blog.github.com/news-insights/company-news/welcome-home-agents/

None of them is self-hosted, and none owns the whole loop (chat + voice + work tracking + code + sandboxes) in one
product. That is CoWork's opening.

---

## 1. Slack

**Messaging, huddles, canvases, lists, workflows**
- Huddles: audio-first calls in any channel or DM, video, up to 2 simultaneous screen shares, drawing and live cursors
  on shared screens, a huddle thread and a notes canvas; up to 50 people on paid plans (25 on video).
  https://slack.com/help/articles/4402059015315-Use-huddles-in-Slack ,
  https://slack.com/blog/productivity/introducing-new-ways-to-work-in-slack-huddles
- AI huddle notes (Jul 2025): transcription, summary, action items, posted to a canvas when the huddle ends.
  https://techcrunch.com/2025/07/17/slack-bolsters-search-with-ai-adds-transcriptions-and-summaries-for-huddles
- Canvases: living documents in a channel or DM with files, apps, rich media, embedded lists; searchable like messages;
  template gallery. https://slack.com/intl/en-in/blog/news/meet-slack-canvas
- Lists: items with subtasks, up to 50 custom fields, table and board views, saved views, a thread per item, version
  history; 1,000 items (5,000 on Enterprise). https://slack.com/help/articles/14455427318291
- Channel templates bundle canvases, lists and workflows as channel tabs.
  https://slack.com/help/articles/33223290843667-Guide-to-Slack-channel-templates
- Workflow Builder: triggers include "list item updated"; external orgs can be allowed to run workflows, with limits
  on connector and custom steps. https://slack.com/help/articles/17542172840595 ,
  https://slack.com/help/articles/14844871922195

**AI and agents**
- Slackbot rebuilt as a personal AI agent, GA 13 Jan 2026 (Business+ and Enterprise+); acts as router to Agentforce
  agents. https://futurumgroup.com/insights/salesforces-slackbot-goes-ga-is-this-the-real-test-for-agentforce/
  (third-party), https://admin.salesforce.com/blog/2026/tdx-announcements-agentforce-slack-updates-for-admins
- Plan split: Business+ gets summaries, recaps, workflow generation and capped Slackbot (15 messages/user/week);
  Enterprise+ gets uncapped Slackbot, enterprise search across connected apps, Agentforce, third-party and custom
  agents. https://slack.com/enterprise
- Slack MCP server and Real-Time Search API GA 17 Feb 2026 (granular, user-consented search scopes); Slackbot MCP client
  (Jun 2026) lets you plug your own MCP servers into Slackbot. https://docs.slack.dev/changelog/2026/02/17/slack-mcp/ ,
  https://slack.com/blog/news/mcp-real-time-search-api-now-available
- Slack Code: code channels are ordinary channels with an agent flag and session metadata (which agent, active /
  waiting / finished, who started it, originating message), a context bar (repo, branch, PR, CI), artifact tabs (diffs,
  HTML previews, canvases), agent-specific slash commands; any app can opt in via its manifest; can't be opened from a
  Slack Connect channel. Slack adds **no permission layer** of its own: any channel member can prompt; whether the agent
  acts is the agent vendor's decision. Retention, legal hold, eDiscovery, EKM and DLP apply unchanged; individual agent
  actions are not separately audited. Sandboxes: not Slack's concern.
  https://slack.com/blog/developers/governance-of-slack-code
- Agents tab shows agent status and lets people stop an agent mid-task.
  https://www.salesforce.com/slack/introducing-slack-code/

**Enterprise (Enterprise+ / Enterprise Grid)**
- Data residency (Business+ and Enterprise+), with regions added through 2026 (Stockholm, Jun 2026); native DLP,
  information barriers, legal holds, Discovery API, audit logs and HIPAA on Enterprise+.
  https://slack.com/help/articles/115003205446-Slack-plans-and-features ,
  https://slack.com/help/articles/115004846068-Slack-updates-and-changes
- Audit logs: UI, CSV export, Audit Logs API for SIEM; kept at most 2 years since 30 Apr 2026.
  https://slack.com/help/articles/360000394286-Audit-logs-on-Enterprise-Grid
- Legal hold by a "Legal Holds Admin" role; holds override canvas and list retention.
  https://slack.com/help/articles/15708101445011-How-data-management-features-apply-to-canvases-and-lists
- EKM: customer-managed keys through AWS KMS (add-on). https://slack.com/trust/security
- SAML SSO and SCIM from Business+; multiple SAML configs and EMM on Enterprise+. https://slack.com/enterprise
- Org-wide and multi-workspace channels, up to 25 default org-wide channels; information barriers block DMs and huddles
  between IdP groups (not shared channels). https://slack.com/help/articles/115001399587 ,
  https://slack.com/help/articles/360056171734-Create-information-barriers-in-Slack
- Slack Connect: one channel shared by up to 250 organisations, each keeping its own copy after disconnect; guests as
  the alternative. https://slack.com/help/articles/115004151203 ,
  https://slack.com/resources/slack-for-admins/guests-vs-channels-in-slack-connect
- 99.99% uptime SLA (Business+ and above), measured quarterly, 10x service credits.
  https://slack.com/intl/en-fi/terms/service-level-agreement
- SOC 2, SOC 3, ISO 27001/27017/27018, FedRAMP Moderate; GDPR, HIPAA and FINRA configurable.
  https://slack.com/resources/why-use-slack/the-value-of-slack-for-government

## 2. Discord

- Roles and permissions: permission bitsets, role hierarchy (you only manage roles below your highest), channel
  overwrites applied in order @everyone → roles → member (deny then allow), category permission sync; Administrator
  bypasses overwrites. https://docs.discord.com/developers/topics/permissions
- "View server as role" to check what a role sees.
  https://support.discord.com/hc/en-us/articles/33023827550359-Discord-Server-Setup-Guide
- Forum channels: one post per topic, required tags (up to 20), post guidelines, list or gallery layout, hide after
  inactivity, AutoMod applies. https://support.discord.com/hc/en-us/articles/6208479917079-Forum-Channels-FAQ
- Stage channels: audio audiences up to 10,000; with video, 1 Go Live + 5 cameras, audience 50–10,000 by boost level.
  https://support.discord.com/hc/en-us/articles/1500005513722-Stage-Channels-FAQ
- Voice channels: drop-in, 25 people with camera on, Go Live/screen share to 50 viewers, text chat inside voice.
  https://support.discord.com/hc/en-us/articles/360041721052-Video-Calls ,
  https://support.discord.com/hc/en-us/articles/33694251638295-Discord-Account-Caps-Server-Caps-and-More
- Community Onboarding: new members answer questions that give them roles and a personal channel list; editable later
  in a "Channels & Roles" tab. https://support.discord.com/hc/en-us/articles/11074987197975-Community-Onboarding-FAQ
- AutoMod: keyword, spam and name filters, works in threads and voice text chat.
  https://support.discord.com/hc/en-us/articles/4421269296535-AutoMod-FAQ
- Linked Roles: gate channels on a verified external connection.
  https://support.discord.com/hc/en-us/articles/10388356626711-Connections-Linked-Roles-Admins
- Apps: bots carry an APP tag; server- or user-installed; slash commands with per-role/user/channel command permissions;
  message components (buttons, selects, layout) and modals; App Directory.
  https://docs.discord.com/developers/quick-start/overview-of-apps ,
  https://docs.discord.com/developers/platform/components ,
  https://docs.discord.com/developers/interactions/application-commands
- Activities: multiplayer web apps in an iframe inside a voice or text channel (Embedded App SDK), launched by people or
  by a bot. https://docs.discord.com/developers/activities/building-an-activity
- Enterprise features (SSO, audit export, retention, legal hold): not found; Discord is a consumer and community
  product.

## 3. GitHub

- Issues: sub-issues (up to 100 children, 8 levels), issue types (up to 25 per org), dependencies, advanced search; GA
  9 Apr 2025; Projects up to 50,000 items. https://blog.github.com/changelog/2025-04-09-evolving-github-issues-and-projects/
- Projects: table, board and roadmap layouts, iteration fields, current and historical (burn-up) charts.
  https://docs.github.com/en/issues/planning-and-tracking-with-projects/customizing-views-in-your-project/customizing-the-roadmap-layout ,
  https://docs.github.com/en/issues/planning-and-tracking-with-projects/viewing-insights-from-your-project/about-insights-for-projects
- Discussions: categories (Q&A with marked answers, announcements, polls), up to 25 per repo/org.
  https://docs.github.com/en/discussions/collaborating-with-your-community-using-discussions/participating-in-a-discussion
- Code search: regex, `symbol:` definitions, path and language qualifiers.
  https://docs.github.com/en/search-github/github-code-search/understanding-github-code-search-syntax
- Actions: hosted and self-hosted runners, larger/GPU runners, static IPs, private networking, custom images.
  https://docs.github.com/en/actions/concepts/runners/larger-runners
- Copilot code review: agentic (tool-calling, runs on Actions) GA 5 Mar 2026; skills and read-only MCP GA Jul 2026;
  reviews bot and agent PRs, no size limit (Aug 2026).
  https://github.blog/changelog/2026-03-05-copilot-code-review-now-runs-on-an-agentic-architecture/ ,
  https://blog.github.com/changelog/2026-08-27-copilot-code-review-resolution-reasons-and-expanded-capabilities/
- Copilot cloud (coding) agent: delegate from chat, issues, PRs, the Agents tab, security alerts, Slack and Teams; runs
  in a cloud sandbox (multi-repo, honours firewall allowlists) or an Actions environment (one repo, 59-minute cap); one
  branch and one PR per task; read-only session if you lack write access; branch rules can block its PRs; shared session
  logs; instructions at personal, repo and org level; custom agents, skills, hooks, MCP.
  https://docs.github.com/en/copilot/concepts/agents/coding-agent/about-coding-agent
- Agent HQ (announced 28 Oct 2025): agents from several vendors on GitHub primitives; mission control across web, VS
  Code, mobile and CLI to assign, steer and track agents in parallel; branch controls for when CI runs on agent code;
  per-agent identity and policy; control plane for allowed agents, models, audit logs; Copilot metrics dashboard.
  https://blog.github.com/news-insights/company-news/welcome-home-agents/
- Claude and Codex agents in public preview on Agent HQ (Feb 2026) (third-party):
  https://www.heyuan110.com/posts/ai/2026-03-13-github-agent-hq-vscode-guide/
- Self-hosted: GitHub Enterprise Server with HA replicas, clustering, built-in backup service (GA 3.20; Backup Utilities
  retired from 3.22). https://docs.github.com/enterprise/admin/guides/installation/backups-and-disaster-recovery ,
  https://docs.github.com/en/enterprise-server@3.22/admin/release-notes

## 4. Linear

- Model: issues belong to teams, scheduled into cycles, grouped into projects, which roll up into initiatives
  (with sub-initiatives). https://linear.app/docs/conceptual-model , https://linear.app/docs/initiatives
- Cycles: auto-created, repeat every N weeks, open issues roll over automatically.
  https://linear.app/docs/use-cycles
- Project milestones and project/initiative updates with health (on track, at risk, off track), reminders to the
  lead, stale detection. https://linear.app/docs/project-milestones ,
  https://linear.app/docs/initiative-and-project-updates
- Triage inbox per team; Triage Intelligence suggests team, project, assignee, labels and duplicates (Business+).
  https://linear.app/docs/triage , https://linear.app/docs/triage-intelligence
- SLAs: rules apply deadlines; fire icon from grey to red; Slack alert 24 h before breach. https://linear.app/docs/sla
- Asks: requests from Slack (emoji, /asks, @mention), email and forms land in Triage, with a synced Slack thread;
  requesters need no Linear account. https://linear.app/docs/linear-asks , https://linear.app/docs/linear-asks-slack
- Customer requests: link demand from Intercom, Zendesk, Front, Slack, Asks to issues; views by customer tier and
  request count. https://linear.app/docs/customer-requests
- Insights: real-time analytics in any view (Business+). https://linear.app/docs/insights
- **Agents as delegates**: assigning an issue to an agent makes it the *delegate*, the person stays the assignee; agents
  show in the assignee menu with a profile page, aren't billed seats, can't sign in or administer; admins install them
  and choose teams; workspace and team **guidance** (markdown, versioned) is given to every agent.
  https://linear.app/docs/agents-in-linear
- **Agent sessions** API: a session opens on @mention or delegation; webhooks `created` and `prompted`; agents emit
  typed activities; session states: working, waiting for input, error, done.
  https://linear.app/developers/agents , https://linear.app/developers/agent-interaction
- Linear Agent (public beta 24 Mar 2026, all plans): native agent in-app, in comments, Slack and Teams; saved skills;
  Code Intelligence (May 2026) gives it repo context; coding sessions with Claude Code or Codex in isolated cloud
  environments (Jun 2026) returning PRs, screenshots, live previews; teammates can join a running session.
  https://linear.app/changelog/2026-03-24-introducing-linear-agent ,
  https://linear.app/changelog/2026-06-11-coding-sessions , https://linear.app/coding-sessions
- Loops / Automations: recurring agent workflows triggered by issue, project, initiative and cycle changes; can edit
  docs and post to Slack; each run is a resumable agent session.
  https://linear.app/changelog/2026-09-14-loops-for-product-management
- Enterprise: SAML, SCIM 2.0, IP restrictions, third-party app approvals on Enterprise; audit log (90 days, stream to
  webhook/SIEM); EU or US region chosen at workspace creation; SOC 2 Type II, HIPAA.
  https://linear.app/docs/saml-and-access-control , https://linear.app/docs/scim , https://linear.app/docs/audit-log ,
  https://linear.app/security
- Self-hosted Linear: not found.

## 5. Others, briefly

**Microsoft Teams**
- Meetings, webinars and town halls (up to 100,000 with add-on); Premium adds intelligent recap with chapters,
  watermarks, sensitivity labels, E2E encryption. https://learn.microsoft.com/en-us/microsoftteams/meeting-webinar-town-hall-feature-comparison
- Facilitator agent in meetings (agenda, notes, tasks), GA; Purview audit, retention and eDiscovery cover its
  interactions. https://techcommunity.microsoft.com/blog/MicrosoftMissionCriticalBlog/mc1387573-explained-what-microsoft-teams-administrators-need-to-know-about-built-in-agent-governance/4567246
- Channel Agent: one per channel, status reports, tasks into Planner, MCP skills; Purview compliance.
  https://learn.microsoft.com/en-us/microsoftteams/copilot-ai-agents-overview ,
  https://learn.microsoft.com/en-us/purview/ai-teams-channel-agent
- Shared channels with other organisations via B2B direct connect: people use their home account, host's conditional
  access applies, audit only on the host side. https://learn.microsoft.com/en-us/microsoftteams/shared-channels ,
  https://learn.microsoft.com/en-us/entra/external-id/b2b-direct-connect-overview

**Mattermost** (self-hosted)
- Enterprise: data retention, legal hold (by user, channel, date range), compliance export (Actiance, Global Relay,
  CSV) on a schedule; air-gapped deployment; Enterprise Advanced for classified networks (FIPS 140-3, STIG images).
  https://mattermost.com/plans/ , https://docs.mattermost.com/administration-guide/compliance-with-mattermost.html
- Mattermost Agents: self-hosted LLMs (Ollama, vLLM) or cloud; MCP connector (v11.3, Jan 2026); tool calls need user
  approval; Playbooks and Boards. https://docs.mattermost.com/administration-guide/configure/agents-admin-guide ,
  https://mattermost.com/blog/mattermost-v11-3-is-now-available/

**Zulip** (open source, self-hostable)
- Topics: every message in a channel has a topic; topics are first-class threads that can be renamed, split and moved.
  https://zulip.com/help/introduction-to-topics
- SAML, OIDC, LDAP, SCIM and compliance exports in the free self-hosted software; paid plans add support.
  https://zulip.com/self-hosting/ , https://zulip.com/help/scim ,
  https://zulip.com/help/export-your-organization

**Notion**
- Custom Agents GA 4 May 2026, run on schedules or triggers (Notion, Slack, Mail, Calendar, meeting notes finished),
  credit-billed; Workers run custom code in a sandbox; AI meeting notes without a bot; Enterprise Search (beta) over
  Slack, GitHub, Drive. https://www.notion.com/releases/2026-07-31 , https://www.notion.com/product/ai

**Coda → Superhuman Docs** (renamed 8 Jul 2026); agents in Docs in beta, MCP server.
https://help.superhuman.com/hc/en-us/articles/46210093285773 , https://blog.superhuman.com/introducing-superhuman-docs/

**Jira (Rovo)**
- Agents in Jira GA May 2026: assign work items to Rovo or third-party agents (e.g. Copilot coding agent) from the
  assignee field, mention them, or run them on a workflow transition; output is private until posted; credit-billed.
  https://jirareleases.atlassian.com/announcements/put-ai-teammates-to-work-right-inside-jira ,
  https://community.atlassian.com/forums/discussion/3194583/introducing-agents-in-jira

**Agent-first products**
- Devin in Slack: @Devin in a thread starts a session that reads the thread, replies there, syncs both ways with the web
  app; "code channels" with status chip, PR tabs, live worklog; approval cards for channel creation and config changes
  (Apply button); keywords (`!ask`, `mute`, `!new`); Slack identity mapped by email. https://docs.devin.ai/integrations/slack
- Cursor cloud agents: @Cursor in Slack, GitHub or Linear, delegate Linear issues, triage rules auto-assign; Automations
  on schedules and events; multiplayer steering from several tools. https://cursor.com/blog/linear ,
  https://cursor.com/docs/cloud-agent
- Factory Delegations (Oct 2026): @Factory in Slack, Teams, Google Chat; assign in Linear or Jira; runs on reusable
  Environments with org Agent Profiles. https://docs.factory.com/delegations
- Cyrus: open-source, self-deployable background agent watching Linear/GitHub/Slack, one git worktree per issue,
  runs Claude Code, Codex, OpenCode and others. https://github.com/cyrusagents/cyrus

---

## Capability areas

For each: table stakes (what a buyer assumes), and the standout (best in class, from whom).

### 1. Real-time messaging and presence
- **Table stakes:** channels (public/private), DMs and group DMs, threads, mentions, reactions, edits, file sharing,
  unread state, presence, search, pins, default channels for new people.
- **Standouts:** Zulip's topics as first-class, movable threads (https://zulip.com/help/introduction-to-topics);
  Discord's forum channels with required tags and gallery view
  (https://support.discord.com/hc/en-us/articles/6208479917079-Forum-Channels-FAQ); Slack's channel templates that
  arrive with canvases, lists and workflows as tabs (https://slack.com/help/articles/33223290843667).

### 2. Roles, permissions and onboarding
- **Table stakes:** server roles, per-channel access, invites, guests, "who can see this channel".
- **Standouts:** Discord's role hierarchy and ordered channel overwrites, "view server as role", onboarding questions that
  hand out roles and channels (https://docs.discord.com/developers/topics/permissions ,
  https://support.discord.com/hc/en-us/articles/11074987197975); Slack's information barriers
  (https://slack.com/help/articles/360056171734).

### 3. Work tracking (issues, cycles, projects)
- **Table stakes:** issues with states, assignees, labels, priorities, sub-issues, dependencies, boards and tables,
  projects with milestones, saved views.
- **Standouts:** Linear's cycles with automatic rollover, initiatives with health, triage inbox with AI routing and
  duplicates, SLAs, Asks from chat, customer requests, Insights (https://linear.app/docs); GitHub's roadmap layout and
  burn-up charts.

### 4. Code collaboration (repositories, PR review, CI)
- **Table stakes:** repositories linked to work, branches and PRs visible from the issue, review comments, CI status,
  code search, merge rules.
- **Standouts:** GitHub's agentic Copilot code review with skills and MCP, mission control branch controls for agent
  code, regex and symbol code search, larger and GPU runners
  (https://github.blog/changelog/2026-03-05-copilot-code-review-now-runs-on-an-agentic-architecture/).

### 5. Agents as members (identity, delegation, sessions)
- **Table stakes (2026):** @mention or assign an agent; it replies in the thread; visible status (working, waiting,
  done, failed); a person stays accountable; admin installs and scopes agents; agent work shows in people's views.
- **Standouts:** Linear's delegate-vs-assignee split, typed agent activities and session states, versioned workspace and
  team guidance (https://linear.app/docs/agents-in-linear , https://linear.app/developers/agent-interaction); Slack Code's
  per-task code channels with plan, diff and preview tabs (https://slack.com/blog/developers/governance-of-slack-code);
  Devin's approval cards with Apply (https://docs.devin.ai/integrations/slack); Vercel Board's claimable tasks with
  leases, dependencies and schema-checked messages (https://vercel.com/blog/introducing-vercel-board); GitHub Agent HQ's
  multi-vendor agents with per-agent policy (https://blog.github.com/news-insights/company-news/welcome-home-agents/).

### 6. Agent runtime and sandboxing
- **Table stakes:** isolated cloud environment per task, network allowlist, repo access that follows the person's
  permissions, PR as output, cost limits.
- **Standouts:** Copilot cloud sandboxes honouring org firewall allowlists, read-only when the person lacks write
  (https://docs.github.com/en/copilot/concepts/agents/coding-agent/about-coding-agent); Vercel's sandbox policy with no
  credential inside the sandbox; Linear coding sessions that self-test in a browser and return screenshots and previews
  (https://linear.app/coding-sessions). Slack explicitly does not provide a runtime.

### 7. Automation and workflows
- **Table stakes:** triggers on events and schedules, steps that post, create work items, call webhooks, approvals.
- **Standouts:** Linear Loops (agent runs on project, initiative and cycle changes, each a resumable session)
  (https://linear.app/changelog/2026-09-14-loops-for-product-management); Slack Workflow Builder with list triggers and
  external-org rules; Jira agents on workflow transitions; Cursor and Factory automations from Slack, GitHub, Linear
  events.

### 8. Docs, knowledge and artifacts
- **Table stakes:** documents attached to a channel or project, templates, comments, version history, embeds of lists
  and work items.
- **Standouts:** Slack canvases plus lists embedded in canvases, artifact tabs in code channels; Notion custom agents on
  triggers and AI meeting notes (https://www.notion.com/releases/2026-07-31); Discord Activities as shared multiplayer
  web apps inside a channel (https://docs.discord.com/developers/activities/building-an-activity).

### 9. Meetings, voice and video
- **Table stakes:** drop-in voice in a channel, video, screen share, a thread beside the call, transcripts and AI notes.
- **Standouts:** Slack huddles' drawing on shared screens and notes canvas
  (https://slack.com/help/articles/4402059015315); Discord's always-on voice channels and stages to 10,000
  (https://support.discord.com/hc/en-us/articles/1500005513722); Teams' intelligent recap with chapters, Facilitator and
  Interpreter agents, town halls to 100,000
  (https://learn.microsoft.com/en-us/microsoftteams/meeting-webinar-town-hall-feature-comparison).

### 10. Search and AI answers
- **Table stakes:** full-text search with filters across messages, files and docs; thread and channel summaries;
  catch-up recaps.
- **Standouts:** Slack enterprise search across connected apps and its MCP server and Real-Time Search API for outside
  agents (https://docs.slack.dev/changelog/2026/02/17/slack-mcp/); GitHub code search by symbol; Linear Code Intelligence
  (repo as shared product context).

### 11. Integrations, platform and API
- **Table stakes:** webhooks, REST/GraphQL API, bot users, slash commands, interactive messages, app directory, OAuth
  scopes, an MCP server.
- **Standouts:** Discord's components and modals with per-role command permissions
  (https://docs.discord.com/developers/platform/components); Linear's agent API (`app:assignable`, `app:mentionable`);
  Slack's opt-in code channel scope; Vercel Board's two-way sync to Slack and GitHub.

### 12. External collaboration
- **Table stakes:** guest accounts limited to chosen channels, clear "external" badges, admin approval.
- **Standouts:** Slack Connect (250 orgs in one channel, each keeps its own copy) (https://slack.com/help/articles/115004151203);
  Teams shared channels with home-tenant identity (https://learn.microsoft.com/en-us/microsoftteams/shared-channels);
  Linear Asks for requesters without accounts.

### 13. Enterprise admin and compliance
- **Table stakes:** SSO (SAML/OIDC), SCIM, admin and custom roles, audit log with export or API, retention policies,
  legal hold, eDiscovery export, DLP, data residency, SOC 2 Type II and ISO 27001, app approvals, IP allowlists, admin
  analytics, 99.9%+ SLA. EnterpriseReady's RBAC ladder: roles → roles scoped to resource groups and custom roles → an
  audit trail of every authorisation decision (https://www.enterpriseready.io/features/role-based-access-control/).
- **Standouts:** Slack Enterprise+ (EKM via customer KMS, native DLP, Discovery API, legal holds overriding retention,
  information barriers, 2-year audit logs, data residency regions, 99.99% SLA, FedRAMP Moderate); Teams/Purview
  covering agent prompts and responses with audit, retention, eDiscovery and DLP
  (https://learn.microsoft.com/en-us/purview/ai-agent-365); GitHub's agent control plane (allowed agents, models,
  audit).
- **Gap to note:** Slack does not audit individual agent actions in code channels and adds no rule on who may prompt an
  agent (https://slack.com/blog/developers/governance-of-slack-code). Agent governance is the least mature area.

### 14. Deployment and operations (self-hosted, air-gapped, HA)
- **Table stakes for self-hosted buyers:** documented install, upgrades, backup and restore, HA, monitoring, offline
  install; EnterpriseReady says private-instance buyers also need lifecycle management (install, config, updates,
  backups) (https://www.enterpriseready.io/features/deployment-options/).
- **Standouts:** Mattermost air-gapped and classified-network deployment with self-hosted LLMs
  (https://mattermost.com/plans/); GitHub Enterprise Server's HA, clustering and built-in backup service; Zulip giving SAML,
  SCIM and compliance export in the free self-hosted software (https://zulip.com/self-hosting/).
- Not found: a self-hosted offering from Slack, Discord, Linear, Notion or Vercel Board.

### 15. Clients and notifications
- **Table stakes:** web, desktop and mobile apps, push notifications with per-channel settings, do-not-disturb.
- **Standouts:** GitHub mission control on web, VS Code, mobile and CLI; Linear Mobile to start and steer coding
  sessions (https://linear.app/coding-sessions). A detailed comparison of clients and notification settings was not
  researched here.
