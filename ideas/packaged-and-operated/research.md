# Research: how collaboration and dev products are packaged and operated (14 Dec 2026)

Sources were read on 14 Dec 2026. "(3rd party)" marks a claim that comes only from a non-vendor page. Where sources disagree, the conflict is noted.

## 1. Editions and licensing

**Mattermost**
- The code ships three ways. Team Edition is the MIT-licensed open-source build. The same project also builds an AGPLv3 "community edition". "Enterprise Edition" is a compiled binary under a commercial licence. https://docs.mattermost.com/product-overview/editions-and-offerings.html
- The Enterprise binary runs unlicensed as **Entry**, which has every Enterprise Advanced feature with server-wide caps, "best suited for teams less than 50 users". The caps include 10,000 messages of visible history, **250 agent queries/month**, 40-minute calls, no HA and no compliance features. Several caps "take effect in a future release". Paid tiers unlock features on the same binary. (same URL)
- Professional (up to about 250 users) adds SSO (OIDC, SAML, LDAP, Entra), MFA and guests. Enterprise adds an HA cluster, compliance exports, retention, audit logs and LDAP group sync. Enterprise Advanced adds classified-information controls, ABAC and "air-gapped deployment workflows". (same URL)
- **Licence key.** A file is uploaded in System Console > About > Edition and License, with `mmctl license upload`, or through `POST /api/v4/license`. It is stored in the DB table `Licenses`. The docs describe no online activation step: the server "only checks for seat count and license end date". In HA every node needs the same licence. Removing a licence keeps the config, but the features stop working. https://docs.mattermost.com/administration-guide/manage/admin/installing-license-key.html · https://docs.mattermost.com/api/reference/upload-license-file
- On Kubernetes the licence is a secret named `mattermost-license`. https://support.mattermost.com/hc/en-us/articles/36907244045588

**GitLab**
- Open core. Code outside `/ee` is MIT Expat. `/ee` is "proprietary but source available". An EE install without a key behaves like CE, and a key unlocks the paid features. https://gitlab.com/gitlab-org/gitlab · https://about.gitlab.com/blog/2018/04/20/gitlab-tiers/
- **Cloud licensing** (default since July 2022, GitLab 14.1+) uses a 24-character activation code. The instance syncs subscription data **daily**. "No fields can be excluded". It is not available on the Free tier. https://about.gitlab.com/pricing/licensing-faq/cloud-licensing/
- **Offline cloud licensing** (15.0+, needs approval) uses a licence file sent by email. The customer exports usage **monthly** and emails it back. Not reporting makes renewal harder, but customers "are not at risk of any downgrades". (same URL)
- Overages are settled by **quarterly reconciliation** (with sync) or an annual true-up (legacy). An expired licence locks features after a 14-day grace period. https://docs.gitlab.com/subscriptions/manage_subscription/ · https://handbook.gitlab.com/handbook/support/license-and-renewals/

**Zulip**
- "100% open-source". "Unlike the competition, you don't pay for SAML authentication, LDAP sync, or advanced roles and permissions. There is no 'open core' catch". https://zulip.com/self-hosting/
- Paid self-hosted plans sell **push notifications and support**, not features. Free covers push for up to 10 users. Basic is $3.50/user/month for unlimited push. Business is $6.67 annual (25-user minimum) and adds support for SAML and LDAP. Enterprise is priced by sales and adds support for OIDC, SCIM and custom development. https://zulip.com/plans/
- On Zulip Cloud, by contrast, SAML is gated to the Plus plan. (same URL)
- Billing counts non-deactivated users, and guests count too. There is no licence key: the server registers with the push service and the admin logs in to plan management. If usage goes over the licences bought, push is paused. https://zulip.com/help/self-hosted-billing

**Sentry**
- Sentry was BSD until 2019, then BSL 1.1, and has been FSL since Nov 2023. FSL-1.1-Apache-2.0 converts to Apache 2.0 after 2 years. https://www.theregister.com/2023/11/20/sentry_introduces_the_functional_source/
- Self-hosted is free. It is "the Business plan without any software limitations and no paid tier", with "no guarantees or dedicated support". Users may not sell it as SaaS. https://develop.sentry.dev/self-hosted/

**Rocket.Chat**
- The core is MIT. `ee/` and `apps/meteor/ee/` are under a proprietary source-available EE licence, in a single codebase. https://docs.rocket.chat/docs/terms-of-use · https://www.rocket.chat/blog/rocket-chat-is-moving-to-a-single-codebase
- Starter is free for up to 50 users and is provisioned automatically from 6.5. Above 50, you can't add users until you upgrade or drop to Community (no cap, core features only). The paid plans are Commercial, Government and Defense. https://docs.rocket.chat/docs/our-plans

**Discourse**
- GPL v2 or later, with a public pledge not to "change the license, or lock features behind proprietary walls". https://github.com/discourse/discourse · https://www.discourse.org/open-source

**Seats: who counts, and do bots and agents count?**
- **GitLab:** billable roles count. Guests are free on Ultimate and billable on Premium. Bots (project and group bots, Support Bot, Ghost) and deactivated or blocked users are not billable. Counts refresh daily. https://github.com/gitlabhq/gitlabhq/blob/master/doc/subscriptions/manage_seats.md
- **GitLab concurrency:** a seat is the maximum number of users using paid features at once. https://handbook.gitlab.com/handbook/support/license-and-renewals/license-and-renewals-glossary
- **Mattermost:** "Bot accounts don't count as a registered user". Bots, deactivated users and synthetic users are excluded. From v11.6, single-channel guests are free up to a 1:1 ratio with licensed users. https://developers.mattermost.com/integrate/reference/bot-accounts/ · https://docs.mattermost.com/product-overview/subscription
- **Slack:** "Bots, invited members, and Single-Channel Guests are free". Only active members are billed, and inactive seats are credited pro rata. https://slack.com/help/articles/218915077-Fair-Billing-Policy
- **Linear:** "Agents are not counted as billable seats". Agents are app users that can be mentioned and assigned but cannot sign in or administer. https://linear.app/docs/agents-in-linear
- **GitHub Copilot cloud agent:** billed by usage, not by agent seat. AI credits replaced premium requests on 1 Jun 2026, and Actions or sandbox compute comes out of an account allowance. https://blog.github.com/news-insights/company-news/github-copilot-is-moving-to-usage-based-billing/ · https://docs.github.com/en/enterprise-cloud@latest/copilot/concepts/agents/coding-agent/about-coding-agent
- **GitHub Enterprise Server:** a licence file from the enterprise account, valid for 1 year. Usage syncs to GHEC weekly via GitHub Connect (user ID and email only), or a JSON file can be uploaded by hand. A person counts once across Server and Cloud. https://docs.github.com/en/enterprise-cloud@latest/billing/how-tos/manage-server-licenses/sync-license-usage

## 2. Install paths

**One-line installers**
- **GitLab Linux package (omnibus):** `curl …/script.deb.sh | sudo bash`, then `sudo EXTERNAL_URL="https://…" apt install gitlab-ee`. An https URL triggers automatic Let's Encrypt. The root password is in `/etc/gitlab/initial_root_password` for 24 hours. https://docs.gitlab.com/install/package/ubuntu/
- **Zulip:** download the tarball (sha256 published), then run `scripts/setup/install --push-notifications --certbot --email=… --hostname=…`. The installer is idempotent and sets up Postgres, RabbitMQ, memcached and Redis. https://zulip.readthedocs.io/en/latest/production/install.html
- **Discourse:** clone `discourse_docker`, run `./discourse-setup` (it asks for host, email and SMTP), then `./launcher rebuild app`. Its own launcher is "the only supported way". https://meta.discourse.org/t/install-discourse-in-production-with-the-official-supported-instructions/142537
- **Sentry:** `./install.sh`, then `docker compose up --wait`. Docker Compose only. Minimum 4 CPU and 16 GB RAM plus 16 GB swap; 32 GB recommended. The docs give "no recommendations or guidance around scaling up" (for example to Kubernetes). https://develop.sentry.dev/self-hosted/

**Kubernetes**
- **Mattermost Operator** is installed by Helm (`helm repo add mattermost https://helm.mattermost.com`; `helm install mattermost-operator …`). The operator is the recommended Kubernetes path. CRDs are upgraded separately. https://docs.mattermost.com/deployment-guide/server/kubernetes/deploy-k8s · https://github.com/mattermost/mattermost-helm/blob/master/charts/mattermost-operator/README.md
- **GitLab Helm chart:** production needs external Postgres, Redis and object storage. Stateful parts such as Postgres and Redis are "not supported" inside Kubernetes. Hybrid (2k-user) is the smallest Kubernetes reference architecture. https://docs.gitlab.com/charts/installation/ · https://docs.gitlab.com/administration/reference_architectures/

**Replicated / KOTS (vendor-agnostic enterprise packaging)**
- The vendor builds `.airgap` bundles. The customer installs with a licence file plus the bundle, either from the admin console or with `kubectl kots install … --license-file … --airgap-bundle …`. An air-gapped instance "does not check for new versions over the internet": every update is a new bundle. https://docs.replicated.com/enterprise/installing-existing-cluster-airgapped
- **Embedded Cluster:** `sudo ./APP install --license license.yaml --airgap-bundle APP.airgap` brings its own k0s cluster. https://docs.replicated.com/embedded-cluster/v2/installing-embedded-air-gap
- Licences carry entitlement fields such as `isAirgapSupported`. https://docs.replicated.com/vendor/licenses-using-builtin-fields

**Air gap**
- **Mattermost:** a runbook in three steps (prepare, move on secure media, deploy), a bill of materials, registry mirroring, and a page of settings that need internet and must be turned off. https://docs.mattermost.com/deployment-guide/air-gapped-operations
- **Mattermost Agents plugin:** "Sovereign AI" uses an "OpenAI Compatible" service type for Ollama (`http://host:11434/v1`) or vLLM. https://docs.mattermost.com/agents/docs/providers · https://github.com/mattermost/mattermost-plugin-agents
- **GitLab offline:** pull, save, transfer, load and push the images into an internal registry. Mirror package repositories. https://docs.gitlab.com/user/application_security/offline_deployments/
- **GitLab Duo Self-Hosted:** vLLM (≥ v0.18.1, `/v1` suffix), Bedrock or Azure OpenAI, mixed per feature. Ollama is not on the supported list. Documentation search falls back to a built-in index when air-gapped. https://docs.gitlab.com/administration/gitlab_duo_self_hosted/supported_llm_serving_platforms/ · https://about.gitlab.com/blog/more-ai-models-for-duo-agent-platform-self-hosted/

## 3. High availability and scale

**GitHub Enterprise Server**
- HA is a primary with replicas, and promotion is **manual** (low-TTL DNS or a load balancer). Load is not spread to the replicas. https://docs.github.com/en/enterprise-server@3.19/admin/monitoring-and-managing-your-instance/configuring-clustering/differences-between-clustering-and-high-availability-ha
- Clustering is for "tens of thousands of developers". GitHub decides who is eligible. "HA … is far simpler than clustering and will accommodate most environments". Nodes need low latency; clustering is not for geographic redundancy. https://docs.github.com/admin/enterprise-management/configuring-clustering/about-clustering
- A whole cluster can have an HA replica in a second datacentre. https://docs.github.com/en/enterprise-server@3.21/admin/monitoring-and-managing-your-instance/configuring-clustering/configuring-high-availability-replication-for-a-cluster

**Mattermost**
- HA is Enterprise-only. Nodes talk by gossip on port 8074 (TCP and UDP). Gossip can't be turned off from 5.36 and is encrypted by default from 10.11. The System Console is read-only in HA so config stays identical. https://docs.mattermost.com/deployment-guide/server/high-availability-cluster-based-deployment
- Postgres runs as a primary plus `DataSourceReplicas` for reads and search replicas. `hot_standby_feedback` is "essential". For up to 10k users the docs suggest 2 app nodes and Postgres with a read replica. https://docs.mattermost.com/administration-guide/configure/environment-configuration-settings · https://docs.mattermost.com/deployment-guide/deployment-architecture

**GitLab reference architectures** (sized by peak requests per second)
- 1k users is 20 API RPS on a single node. 2k is 40, 3k is 60 (the smallest HA design), 5k is 100, 10k is 200, 25k is 500 and 50k is 1000. https://docs.gitlab.com/administration/reference_architectures/
- At ≤2k users GitLab recommends a standalone install with backups. For HA, use a reduced 3k design. https://docs.gitlab.com/administration/reference_architectures/1k_users/

**Zulip**
- RAM by daily active users: 4 GB at 25+, 8 GB at 100+, 16 GB plus 16 GB for the DB at 400+, 32 GB plus 32 GB at 2000+. https://zulip.readthedocs.io/en/latest/production/requirements.html
- Tornado (the real-time push service) shards by organization or by user ID above a few thousand daily active users. Zulip recommends "a hot spare rather than load-balancing for most installations". (same URL)
- The Zulip community server ran with 12k accounts and about 300 daily active users on a single 16 GB, 4-core box. (same URL)

**ASP.NET Core SignalR scale-out**
- Self-hosted: use the Redis backplane (`Microsoft.AspNetCore.SignalR.StackExchangeRedis`). Sticky sessions are still needed. Messages sent while Redis is down are **lost**, not buffered. Redis should be in the same datacentre. https://learn.microsoft.com/en-us/aspnet/core/signalr/redis-backplane?view=aspnetcore-10.0
- Azure SignalR Service proxies the connections, so no sticky sessions are needed. https://learn.microsoft.com/en-us/aspnet/core/signalr/scale?view=aspnetcore-10.0

**SQLite**
- SQLite has "unlimited … readers" but "only … one writer at any instant". It suits most sites under about 100k hits/day. Use client/server "if … write-intensive or … requires multiple servers". https://www.sqlite.org/whentouse.html
- **Litestream** streams the WAL to S3 for DR. It is backup and restore, not HA (3rd party). **LiteFS** is FUSE-based with one primary, asynchronous replication (acknowledged writes can be lost on failover) and Consul leases (3rd party). **rqlite** is a Raft cluster: strongly consistent, with slower writes across distance (3rd party). https://onidel.com/blog/sqlite-replication-vps-2025 · https://elsolitario.org/en/2026/10/24/distributed-sqlite-rqlite-dqlite-litestream-and-more/

## 4. Backup, restore and DR

**GitHub Enterprise Server**
- The built-in **backup service** is GA in 3.20 (17 Mar 2026). It is scheduled from the Management Console, with full then incremental backups on a dedicated volume, an SSH remote archive, and backup from an HA replica or a cluster node. https://docs.github.com/en/enterprise-server@3.20/admin/backing-up-and-restoring-your-instance/backup-service-for-github-enterprise-server
- backup-utils is retired from 3.22. https://blog.github.com/changelog/2026-03-17-github-enterprise-server-3-20-is-now-generally-available/
- 3.20.10 fixed a bug where backups silently left out pre-receive hooks. https://docs.github.com/en/enterprise-server@3.20/admin/release-notes

**GitLab**
- The backup task leaves out config and secrets: back up `gitlab-secrets.json` (it holds the DB encryption key) and `gitlab.rb` separately. Object storage is not included either. https://docs.gitlab.com/administration/backup_restore/backup_gitlab/
- A restore must go to **the same version and edition**. Check it afterwards with `gitlab:doctor:secrets`. https://docs.gitlab.com/administration/backup_restore/restore_gitlab
- Geo: secrets and SSH host keys must be identical on every site, and some data (for example a registry on local disk) is copied by hand. https://docs.gitlab.com/administration/geo/disaster_recovery/planned_failover/
- GitLab Dedicated publishes **RTO ≤ 8 h and RPO ≤ 4 h** (backups every 4 h). https://docs.gitlab.com/administration/dedicated/disaster_recovery/

**Mattermost**
- Three stores to back up separately: the DB, the config directory (which holds SAML certificates) and local files (not needed on S3). The server should be stopped for a consistent backup. There is an active/passive DR guide. https://docs.mattermost.com/deployment-guide/backup-disaster-recovery
- Losing config.json loses `AtRestEncryptKey` and the public-link salt (3rd party). https://vpssnaps.com/learn/applications/mattermost-backup

**Zulip**
- `manage.py backup` writes one tarball with the DB, `/etc/zulip` secrets and uploads. A restore needs the same Zulip version, OS and Postgres version. https://zulip.readthedocs.io/en/stable/production/export-and-import.html
- Built-in wal-g gives a daily base backup plus continuous WAL (point-in-time recovery, 30-day retention), with a Prometheus exporter to watch that backups run. (same URL)

**Terms and drills**
- RPO is "the acceptable amount of data loss measured in time". RTO is the maximum acceptable downtime. The four DR patterns are backup/restore, pilot light, warm standby and active/active. https://docs.aws.amazon.com/pdfs/whitepapers/latest/disaster-recovery-workloads-on-aws/disaster-recovery-workloads-on-aws.pdf
- Test restores, not just backups. https://sre.google/sre-book/data-integrity/
- Restore drills onto a freshly built host, timed (3rd party). https://massivegrid.com/blog/restore-testing/

## 5. Observability

**.NET built-in metrics**
- ASP.NET Core meters: `Microsoft.AspNetCore.Hosting` (`http.server.request.duration`, `http.server.active_requests`), `…Server.Kestrel` (`kestrel.active_connections`, `kestrel.queued_connections`), `…Http.Connections` (`signalr.server.connection.duration`), plus Routing, Diagnostics and RateLimiting. https://learn.microsoft.com/en-us/aspnet/core/log-mon/metrics/metrics?view=aspnetcore-10.0
- The OTel packages include an OTLP exporter and `OpenTelemetry.Exporter.Prometheus.AspNetCore`. Aspire ServiceDefaults turn on OTLP only when `OTEL_EXPORTER_OTLP_ENDPOINT` is set. https://learn.microsoft.com/en-us/dotnet/core/diagnostics/observability-with-otel
- OTLP into Prometheus's OTLP receiver is "best practice". https://opentelemetry.io/docs/languages/dotnet/exporters/
- Microsoft publishes ready-made .NET Grafana dashboards. https://github.com/microsoft/aspire/tree/main/src/Grafana

**Health checks**
- Map `/healthz/live` with `Predicate = _ => false` (process only) and `/healthz/ready` filtered on the "ready" tag (dependencies). https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/health-checks

**What products ship**
- **GitLab:** the Linux package bundles Prometheus and exporters, on by default on `localhost:9090`. Bundled Grafana and the self-monitoring project were **removed in 16.0**. GitLab still publishes default Grafana dashboards for you to run. No default core alert rules were found. https://docs.gitlab.com/administration/monitoring/prometheus/
- **Mattermost:** `/metrics` needs an Enterprise licence (Entry and Enterprise, not Professional). Official dashboards include Grafana 15582. Their pre-set alerts cover CPU, memory, goroutines, API errors/s and mean API latency. The Metrics plugin stores metrics without Prometheus, and is turned on automatically with performance monitoring from v12.2. https://docs.mattermost.com/administration-guide/scale/deploy-prometheus-grafana-for-performance-monitoring · https://docs.mattermost.com/administration-guide/scale/performance-alerting

## 6. Release management

**GitHub Enterprise Server**
- Feature releases come roughly quarterly (3.20 Mar, 3.21 Jun, 3.22 Sep, 3.23 Dec 2026), each with a release candidate. At least the 4 latest are supported, about 12 months from release. After closing down there are no patches, "even for critical security issues". https://docs.github.com/enterprise-server/admin/all-releases

**GitLab**
- A monthly minor release on the **third Thursday**. Bug fixes go to the current release only. Security fixes go to the current release plus the 2 before it (about 13 weeks). Patches come twice a month. https://docs.gitlab.com/policy/maintenance/
- GitLab.com is deployed many times a day. The self-managed release is cut from code already running on .com, so .com users get changes first. Dedicated tracks **one release behind**. https://handbook.gitlab.com/handbook/engineering/releases/monthly-releases/ · https://docs.gitlab.com/17.9/subscriptions/gitlab_dedicated/

**Mattermost**
- A monthly release on the **16th**, supported about 3 months. Security fixes are backported to the 3 previous monthly releases. https://docs.mattermost.com/product-overview/release-policy
- **ESR** every 9 months, supported for 12 months (10.11 was the first under this cadence). Admins are emailed 3 months before an ESR's support ends. https://docs.mattermost.com/product-overview/release-policy · https://mattermost.com/blog/extended-support-release-lifecycle-update-enhanced-upgrade-experience-for-admins/
- Cloud and self-hosted get the same version number since v9.2, with Cloud having been "cloud-first" before. Cloud Dedicated rolls out with a 24-hour soak. https://forum.mattermost.com/t/unified-mattermost-changelog-for-self-hosted-and-cloud-deployments/17273 · https://docs.mattermost.com/product-overview/cloud-subscriptions

**Version naming**
- GHES uses 3.x.y. GitLab and Mattermost use major.minor.patch with a monthly minor. (URLs above)

## 7. Hosted offerings, SLAs and hybrid

**Single-tenant and shared hosting**
- **Mattermost Cloud Shared:** isolated deployments on shared infrastructure, where peak times "might affect performance". https://docs.mattermost.com/product-overview/cloud-shared
- **Mattermost Cloud Dedicated:** a private Kubernetes cluster, multi-AZ, zero-downtime upgrades, failover to a second region. https://docs.mattermost.com/product-overview/cloud-dedicated
- **GitLab Dedicated:** single-tenant in a separate AWS account per customer, on the Cloud Native Hybrid reference architecture with HA. Bring your own KMS key. Weekly maintenance windows. A **99.5% monthly SLO**. Custom server hooks are not allowed. https://docs.gitlab.com/17.9/subscriptions/gitlab_dedicated/
- **GitHub Enterprise Cloud with data residency (GHE.com):** a dedicated subdomain on Azure in the EU, Australia, US or Japan. Enterprise Managed Users only, and some Copilot features are missing. https://docs.github.com/en/enterprise-cloud@latest/admin/data-residency/about-github-enterprise-cloud-with-data-residency

**SLAs and credits**
- **GitHub (Enterprise Cloud, Actions, Packages):** 99.9% per quarter. Credits are 5% below 99.9%, 10% below 99.5% and 25% below 99.0%. They must be claimed in writing within 30 days. https://github.com/customer-terms/github-online-services-sla
- **Atlassian:** Premium 99.9% and Enterprise 99.95% per month. Standard has no SLA. Credits are 5–50% and claimed by ticket within 15 days. https://www.atlassian.com/legal/sla
- **Slack:** the 2019 SLA gave 99.99% per quarter on Business+ with 10× credits. A July 2024 version reportedly promises only "commercially reasonable efforts" (3rd party, unconfirmed). https://slack.com/intl/en-ca/terms/service-level-agreement · https://ontracko.com/blog/does-slack-pay-sla-credits
- Slack's status page has a public JSON API (`/api/v2.0.0/current` and `/history`). https://docs.slack.dev/reference/slack-status-api/

**Hybrid: the vendor runs the control plane, the customer runs the compute (all connect out)**
- **GitHub Actions self-hosted runners:** an HTTPS long poll held for 50 s, then reopened. No inbound connections. A runner is removed after 30 days without contact. https://github.com/orgs/community/discussions/26630
- **Buildkite:** the agents are open source and poll over HTTPS. Code and secrets never pass through Buildkite, and signed pipelines are supported. The control plane can't be self-hosted. https://buildkite.com/docs/pipelines/advantages/faq
- **HCP Terraform agents:** outbound-only, grouped into **agent pools**, with one token per pool shown once. Request forwarding reaches private APIs back over the open connections. https://developer.hashicorp.com/terraform/cloud-docs/agents · https://developer.hashicorp.com/terraform/cloud-docs/agents/request-forwarding
- **GitLab runners:** poll every `check_interval` (3 s). The runner is created in the UI and authenticates with a `glrt-` token shown once. Registration tokens are deprecated. https://docs.gitlab.com/runner/register/

## 8. Agent and sandbox platforms

**E2B**
- The infrastructure is Apache-2.0: Terraform with Nomad, Consul and Firecracker. GCP is fully supported, AWS is beta, and nested KVM is required. Enterprise customers can get BYOC. https://github.com/e2b-dev/infra
- Reportedly repackaged recently as "E2B Embed" (single host on Compose, or Kubernetes) (3rd party). https://sandbox-sdk.app/blog/e2b-self-hosted

**Daytona**
- The open-source repo is archived. The last AGPL release (v0.190.0, Jun 2026) runs as a Compose stack (API, runners, Postgres, Redis) that is "unsuitable for production". Bring-your-own-runner remains, connecting to Daytona's control plane. The Nightona fork continues it (3rd party). https://bex.co/blog/2026/09/09/daytona-closed-source-self-hostable-meaning · https://github.com/nightona-co/nightona

**Modal**
- Not self-hostable (3rd party). It pushes logs and container metrics, tagged with `sandbox_id`, to any OTLP HTTPS endpoint configured per workspace. https://modal.com/docs/guide/otel-integration · https://helixml.tech/blog/self-hosted-agent-sandboxes

**Coder**
- A Helm chart for the control plane plus a separate chart for **external provisioners** (move out past 5 per replica).
- **Workspace proxies** (Premium) are deployed from the main chart.
- Every component exposes Prometheus on `:2112` when `CODER_PROMETHEUS_ENABLE` is set. An observability chart bundles Grafana, Prometheus, Loki and Alertmanager.
- Sources: https://coder.com/docs/admin/provisioners · https://coder.com/docs/tutorials/best-practices/scale-coder · https://coder.com/docs/admin/networking/workspace-proxies

## What this means for a self-hosted people-and-agents chat on .NET + SQLite with an event log and outbound-connecting pools

1. **Licensing.** Pick one model: Zulip's "everything free, pay for support and push" or one binary with a licence file (Mattermost, GitLab EE). The file should be verified offline (seats and end date), and online sync should be optional, as in GitLab's offline cloud licensing. Don't charge for SSO.
2. **Seats.** Count people, not agents. Mattermost, GitLab, Slack and Linear all exclude bots and agents. Charge for agent usage (models, sandbox time), as Copilot does, if at all.
3. **Install.** One command on one host (omnibus, Zulip, Discourse) is the main path. Add Helm or an operator second. Ship air-gap bundles (a list of images, registry mirroring, a page of settings that phone home) and OpenAI-compatible model URLs (vLLM, Ollama).
4. **SQLite.** One writer and one host match the ≤2k-user standalone designs GitLab and Zulip recommend. HA for that should be a hot spare fed by streamed WAL (Litestream) plus restore drills. Postgres becomes the real answer once multiple active servers are needed.
5. **SignalR.** Running more than one active node needs Redis plus sticky sessions, and messages are lost during a Redis outage. The event log should be the source of truth, with clients catching up from it rather than trusting the backplane.
6. **Backups.** Make one command cover the DB, the event log, files and **secrets** together. GitLab and Mattermost both warn about secrets kept outside the backup. Restore only to the same version, check secrets after the restore, and put RPO and RTO numbers in the docs (Dedicated: 4 h and 8 h).
7. **Observability.** Expose OTLP plus a Prometheus endpoint built from the ASP.NET meters, live and ready probes, a Grafana dashboard, and a handful of shipped alerts (5xx rate, latency, pool offline, runner offline, backup age).
8. **Pools.** They match the industry's hybrid pattern: outbound long-poll or WebSocket, per-pool tokens shown once, stale ones pruned automatically (GitHub: 30 days). The same design lets a hosted control plane drive compute the customer runs.
9. **Releases.** A dated rolling version fits GitLab's .com-first flow. Enterprises will ask for an ESR-like line (Mattermost: every 9 months, 12 months of support) with security backports. Decide that window early.
10. **Hosting.** Hosted means shared and isolated (Mattermost Shared), then dedicated single-tenant (GitLab Dedicated). The usual SLA is 99.5–99.9%, with credits as the only remedy. A status page with a JSON API is table stakes.
