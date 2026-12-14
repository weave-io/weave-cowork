# Changes and reviews: how the best products do it, and what hosting git costs

Research for the "changes and reviews" prototype. As of 14 December 2026. Vendor docs unless marked **(third-party)**.
"(snippet)" means the fact came from a search result summary of that page, not a full fetch of it. "Not found" means I looked and didn't find it.

## 1. GitHub pull requests

### Reviews, threads, suggestions
- A review is submitted as one of three: **Comment**, **Approve** ("ready to merge"), **Request changes** ("should address before merging"). Anyone with read access can review; requesting a review needs write access. https://docs.github.com/en/pull-requests/collaborating-with-pull-requests/reviewing-changes-in-pull-requests/about-pull-request-reviews
- Line and multi-line comments (shift-click a range). Comments can be batched with **Start a review** → **Submit review** ("avoids sending multiple notifications"); for Copilot PRs batching also stops Copilot acting on each comment before the review is done. https://docs.github.com/en/pull-requests/collaborating-with-pull-requests/reviewing-changes-in-pull-requests/commenting-on-a-pull-request
- A conversation can be resolved by the PR's author or anyone with write access; it collapses as resolved. The Files tab filters unresolved / resolved / outdated. (same URL)
- Suggested changes: the author applies one (**Commit suggestion**) or batches several (**Add suggestion to batch** → **Commit suggestions**); either way it's one commit on the head branch. Every suggester becomes a co-author; whoever applies is co-author and committer. Needs write access. https://docs.github.com/en/pull-requests/collaborating-with-pull-requests/reviewing-changes-in-pull-requests/incorporating-feedback-in-your-pull-request
- Which suggestions can't be applied (outdated, resolved): not found in that page.

### CODEOWNERS and required reviewers
- `CODEOWNERS` in `.github/`, root or `docs/` (first found wins), read from the PR's **base** branch; last matching pattern wins. Owners are auto-requested on non-draft PRs. https://docs.github.com/en/repositories/managing-your-repositorys-settings-and-features/customizing-your-repository/about-code-owners
- Code owners need explicit write access; with "Require review from Code Owners", approval from **any one** listed owner suffices. Give CODEOWNERS itself an owner. (same URL)

### Branch protection / rulesets
- Required approvals (a number); **dismiss stale approvals** when the approved diff changes (new push or Update branch); **require approval of the most recent push** by someone other than the pusher (docs call dismiss-stale the safer choice). https://docs.github.com/en/repositories/configuring-branches-and-merges-in-your-repository/managing-protected-branches/about-protected-branches
- Required status checks must be successful, skipped or neutral; **strict** (default) means the branch must be up to date with base first; a check can be pinned to a specific GitHub App. (same URL)
- **Require conversation resolution**: "all comments on the pull request to be resolved before it can be merged." Also: require merge queue, signed commits, linear history; admins bypass unless "Do not allow bypassing" is on. (same URL)

### Merge methods, auto-merge
- Merge commit (`--no-ff`), squash (one commit, loses original authorship/timing), rebase (commits replayed individually with new SHAs, not signed). https://docs.github.com/en/repositories/configuring-branches-and-merges-in-your-repository/configuring-pull-request-merges/about-merge-methods-on-github
- Auto-merge merges once required reviews and checks pass; anyone with write can enable it; it's **disabled if someone without write pushes to the head branch** or the base changes. With a required merge queue, "Merge when ready" replaces it. https://docs.github.com/en/pull-requests/collaborating-with-pull-requests/incorporating-changes-from-a-pull-request/automatically-merging-a-pull-request

### Merge queue
- Each queued PR gets a temporary branch `gh-readonly-queue/{base}/…` = latest base + every PR ahead of it + this PR (a different SHA from the PR); CI must trigger on the `merge_group` event or checks never run and the merge fails. https://docs.github.com/en/repositories/configuring-branches-and-merges-in-your-repository/configuring-pull-request-merges/managing-a-merge-queue
- On a failed check, conflict or timeout the PR is **removed** (reason in its timeline) and groups behind it are **rebuilt without it**. Option "Only merge non-failing PRs" off: a failed PR can still land if a later group containing it passes (flaky tests). (same URL)
- Knobs: build concurrency 1–100 `merge_group` dispatches; min/max PRs per merge 1–100 plus wait time; status-check timeout; jumping the queue rebuilds everything in flight. (same URL)

### Copilot code review
- Agentic: analyses the whole repository, uses tools, repo skills and MCP servers; runs on Actions runners (falls back to non-agentic review if Actions fails). https://docs.github.com/en/copilot/concepts/agents/code-review
- **Can approve** since 1 Sep 2026 (preview), GA 28 Oct 2026; off by default, enabled per enterprise/org/repo, repo admins can restrict to file paths. When enabled its approval **counts toward required approvals**; a new push dismisses it like a person's. https://github.blog/changelog/2026-09-01-copilot-code-review-can-now-approve-pull-requests/ · https://github.blog/changelog/2026-10-28-copilot-code-review-merge-with-confidence-with-max-and-approvals/ (snippet)
- "By default, Copilot's reviews do not count toward required approvals." Every review includes an approval assessment. Automatic review via rulesets or personal settings; rulesets win. https://docs.github.com/en/copilot/concepts/agents/code-review
- Whether a Copilot approval satisfies a CODEOWNERS requirement: not documented (third-party: assume not). https://dev.to/pwd9000/copilot-can-now-approve-pull-requests-should-it-count-toward-your-branch-protection-2b78 (third-party)
- Whether Copilot submits a formal "Request changes": not found.

### Copilot cloud agent (formerly coding agent)
- Pushes only to its own `copilot/` branch; opens **draft** PRs that "must be reviewed and merged by a human"; cannot mark Ready for review, approve or merge. https://docs.github.com/en/copilot/concepts/agents/cloud-agent/risks-and-mitigations
- **The person who asked can't approve it**; for PRs under Copilot's own identity "one more approval is required." Only users with write access can trigger it; comments from others are never shown to the agent. (same URL)
- **Actions don't run** on its pushes until someone with write clicks **Approve and run workflows** (treated like an outside contributor). Since 13 Mar 2026 an admin can opt out per repo. https://docs.github.com/en/copilot/concepts/agents/cloud-agent/risks-and-mitigations · https://github.blog/changelog/2026-03-13-optionally-skip-approval-for-copilot-coding-agent-actions-workflows/ (snippet)
- `@copilot` in a comment on **any** PR makes it push commits to that PR's branch (default since 24 Mar 2026; before, it opened a PR on top). Review comments can be delegated to it. https://docs.github.com/en/copilot/how-tos/use-copilot-agents/cloud-agent/use-cloud-agent-on-github · https://github.blog/changelog/2026-03-24-ask-copilot-to-make-changes-to-any-pull-request/ (snippet)
- "Agent Merge" / **Watch and fix** in the merge box: Copilot fixes failed workflows and conflicts while auto-merge waits. https://docs.github.com/en/copilot/concepts/agents/coding-agent/about-coding-agent

## 2. GitLab merge requests
- Approval rules are Premium/Ultimate. No rule → anyone can approve; named rules (many, one approval counts for every rule the approver is in); code-owner rule; security approval policies (Ultimate). Max 100 required; 0 = optional. https://docs.gitlab.com/user/project/merge_requests/approvals/rules/
- Authors can't approve their own MR by default ("Prevent merge request creator approval"); committers **can** unless "Prevent committers approval" is on. (same URL)
- Reset approvals on push: not on that page (it's under approval settings; not fetched).
- Code Owners (Premium/Ultimate): first CODEOWNERS among root, `docs/`, `.gitlab/`; last match wins; enforced only on protected branches with code-owner approval on; supports sections, optional sections and multiple approvals per section (syntax on a separate page, not fetched). https://docs.gitlab.com/user/project/codeowners/
- Merge trains (Premium/Ultimate): pipelines test A, A+B, A+B+C against target, in parallel; default max 20 parallel, queue unlimited; configurable per project since 19.0. https://docs.gitlab.com/ci/pipelines/merge_trains/
- On failure the MR is dropped and every MR behind it restarts without it; a failed train pipeline can't be retried, you re-add the MR. (same URL)
- Duo: assign or mention `@GitLabDuo`. Two variants: **Code Review Flow** (agentic, repo-wide context, follow-up reviews, billed by credits, can re-review on push) or non-agentic Duo Code Review (Duo Enterprise seat). Whether Duo approves or counts toward approvals: not found. https://docs.gitlab.com/user/project/merge_requests/duo_in_merge_requests/

## 3. Gerrit
- A **change** is one commit under review, identified by a `Change-Id:` footer (added by the commit-msg hook); amending with the same Change-Id uploads a new **patch set**; only the latest patch set is submitted. https://gerrit-review.googlesource.com/Documentation/concept-changes.html
- **Code-Review** −2..+2: −2 "shall not be submitted" (blocks, sticks across patch sets), −1 prefer not, +1 "someone else must approve", +2 approved. **Verified** −1..+1, often voted by CI. https://gerrit-review.googlesource.com/Documentation/config-labels.html
- Sticky votes via `copyCondition` (Code-Review default: carries over a trivial rebase; Verified: only no-code-change). Outdated votes notify the uploader and put voters back in the attention set. (same URL)
- **Submit requirements** in `project.config`: `submittableIf`, `applicableIf`, `overrideIf` as change queries, e.g. `label:Code-Review=MAX,user=non_uploader AND -label:Code-Review=MIN`. Statuses: NOT_APPLICABLE, UNSATISFIED, SATISFIED, OVERRIDDEN, FORCED, ERROR. https://gerrit-review.googlesource.com/Documentation/config-submit-requirements.html
- **Attention set**: who is expected to act now ("Your turn" on the dashboard). Replying removes you; a reviewer replying adds the owner; adding reviewers adds them; a new patch set alone doesn't change it; submit/abandon/WIP clears it; service users (bots) are never added. https://gerrit-review.googlesource.com/Documentation/user-attention-set.html

## 4. Graphite
- Stacks: `gt create` makes a new branch per change on top of the current one ("treats branches as if they were commits"). https://graphite.com/docs/create-stack
- Review: open a PR from the inbox, **Show stack** (S), review bottom-up; merge one PR or the whole stack; version dropdown compares iterations. https://graphite.com/docs/review-pull-requests (snippet)
- Inbox: email-like sections (needs your review, returned to you, waiting…), five defaults, custom filters. https://graphite.com/docs/key-features (snippet)
- Sync: every PR, comment and reaction syncs both ways with GitHub; it uses GitHub webhooks "to pick up events faster without hitting rate limits"; commits link out to GitHub. https://graphite.com/docs/evaluating-tools (snippet)
- Merge queue is "stack-aware": an enqueued stack is validated in parallel; Graphite-only fast-forward merge avoids rerunning CI. Not compatible with GitHub's merge queue (turn that off); enforcement needs branch protection + Graphite's app. Comments on the PR when queued, merged, failed/removed. Failure strategy (bisection): not found on that page. https://graphite.com/docs/graphite-merge-queue
- AI reviewer: Diamond, now **Graphite Agent** (since Oct 2025); inline comments with full-codebase context, custom rules as prompts. Whether it formally approves: not found (all sources describe it as a commenter). https://graphite.com/docs/ai-reviews (snippet). Graphite was acquired by Anysphere (Cursor), Dec 2025. (third-party, snippet)

## 5. Self-hosted git as an embedded backend

### Forgejo
- Licence **GPLv3+ since v9.0** (Oct 2024), earlier MIT; API swagger stays MIT. Redistributing binaries means shipping source. https://forgejo.org/2024-08-gpl/
- Single Go binary + git + git-lfs; SQLite works with no setup ("good enough for at least 10 users"), or MySQL/Postgres. https://forgejo.org/docs/latest/admin/installation/binary/
- RAM: no official minimum. ~100–200 MB idle; 512 MB–1 GB for a small SQLite instance. (third-party) https://selfhostvps.com/en/forgejo-vps-requirements/ · https://futurion.blog/forgejo-vs-gitlab-ce-on-a-small-vps-ram-ci-runners-and-the-upgrade-treadmill/
- PR review API: `POST /api/v1/repos/{owner}/{repo}/pulls/{index}/reviews`, event `APPROVED|REQUEST_CHANGES|COMMENT|PENDING` (not GitHub's `APPROVE`; an unknown value silently makes a pending review). https://code.forgejo.org/api/swagger/#/repository/repoCreatePullReview ; pitfall (third-party): https://github.com/tibrezus/harmostes/pull/471
- **AGit**: `git push origin HEAD:refs/for/main/<topic>` opens a PR without a fork or a branch, needing only permission to open PRs; `-o title=… -o description=… -o force-push=true` updates it. Fits agents pushing through a proxy. https://forgejo.org/docs/latest/user/agit-support/
- Actions runner: separate process, "not recommended" on the same machine as Forgejo; host runners have no isolation; Docker socket not shared by default (changed after a 2025 audit). https://forgejo.org/docs/latest/admin/actions/runner-installation/ · https://forgejo.org/docs/v15.0/user/actions/security/
- Federation (ForgeFed): experimental; federated stars and user following only; no federated PRs/issues; breaking changes possible without warning. https://forgejo.org/faq/ · https://forgejo.org/2026-05-monthly-report/ . Latest: v17.0.2 / LTS v15.0.12 (18 Nov 2026). (third-party, snippet) https://feneas.org/git-hosting/gitea-vs-forgejo/

### Gitea
- **MIT**; Go, runs on Linux/macOS/BSD/Windows, x86/ARM/RISC-V; Gitea Actions with its own runner (`act_runner`), reuses GitHub Actions workflows. https://github.com/go-gitea/gitea
- Claims "Low RAM/CPU usage" (no figures); "interaction with other instances": limited. https://docs.gitea.com/installation/comparison
- Same review API shape as Forgejo (shared code). (third-party) https://github.com/tibrezus/harmostes/pull/471

### Soft Serve (Charm)
- MIT; SSH/HTTP/git daemon, SQLite or Postgres, collaborators with access levels, webhooks (push, collaborators, branch/tag), server hooks; **no PRs or reviews**. The repository is now **archived/sunset: "No further security updates will be applied."** https://github.com/charmbracelet/soft-serve

### Plain git smart HTTP (`git http-backend`)
- A CGI program from git itself: smart-HTTP fetch and push (and protocol v2). It does no auth: the web server authenticates and passes `REMOTE_USER`; push (`receive-pack`) is on only for authenticated users by default. Repos via `GIT_PROJECT_ROOT`. https://git-scm.com/docs/git-http-backend
- Cost: no PRs, reviews, UI or API; CoWork would own refs, review state and diffs itself; hooks (`pre-receive`) are where branch rules go.

### .NET libraries
- **LibGit2Sharp/libgit2 are client-only**: no server-side upload-pack/receive-pack. The maintainer: a server must speak the smart protocol, negotiate server-side and enforce rules itself; only `PackBuilder`/`Indexer` exist as building blocks. The usual answer is shelling out to `git` / `git http-backend`. https://github.com/libgit2/libgit2sharp/issues/1384 · https://github.com/libgit2/libgit2/issues/5605

## 6. Code search
- GitHub code search: regex `/…/` (no look-around), case-insensitive by default; `symbol:` finds **definitions** (not references) via Tree-sitter in 21 languages incl. C#, TypeScript; `path:` globs; `repo:` needs full names (no regex). File size or branch limits: not on that page. https://docs.github.com/en/search-github/github-code-search/understanding-github-code-search-syntax
- **zoekt**: Apache-2.0, trigram index, substring + regex, ctags symbols for ranking, maintained by Sourcegraph; `zoekt-indexserver` + `zoekt-webserver`, container image. https://github.com/sourcegraph/zoekt
- zoekt index ≈ **3–3.5× corpus** on disk, ≈1.2× corpus in RAM; ≤1 GB content per shard. https://github.com/sourcegraph/zoekt/blob/main/doc/design.md
- **Sourcegraph**: one Enterprise plan "starting at $16K" a year minimum; self-hosted or single-tenant cloud; no free plan. https://sourcegraph.com/pricing . Relicensed from Apache 2.0 to a non-open "Sourcegraph Enterprise" licence in June 2023. (third-party) https://en.wikipedia.org/wiki/Sourcegraph
- **Forgejo** code search: `REPO_INDEXER_TYPE` = `bleve` (default), `elasticsearch` or **`zoekt`**; off by default; bleve uses "about 6 times more than the repository size"; without the indexer, search is per repository only. https://forgejo.org/docs/latest/admin/config-cheat-sheet/
- **Gitea**: `bleve` or `elasticsearch` (OpenSearch-compatible), no zoekt; unindexed per-repo search uses `git grep`. https://docs.gitea.com/administration/config-cheat-sheet/ · https://docs.gitea.com/administration/repo-indexer/ (snippet)

## 7. Mirroring PRs into your own UI
- **Linear**: links by issue id in branch name or PR title, or magic words ("fixes ENG-123") in the description/commit; PR states drive issue status by team automation (per target branch). https://linear.app/docs/github-integration (snippet; the page body was not fetchable)
- Linear has a **Reviews** inbox (review requests, approvals, comment mentions, team requests) and **Diffs**: review and merge in Linear, with comments, checks and reviews syncing both ways; mentions sync both ways. https://linear.app/changelog/2025-01-23-pull-request-reviews (snippet)
- **Graphite**: bidirectional sync over GitHub webhooks to avoid rate limits (see section 4).
- **Reviewable**: syncs assignees, comments and approvals; Reviewable-only state (file review marks, discussion dispositions: Discussing/Blocking/Working/Satisfied/Informing) **does not sync**; line comments often become **one combined top-level GitHub comment** because of API limits. Webhooks: `issue_comment`, `pull_request_review`, `pull_request_review_comment`, `pull_request_review_thread`; unconnected repos sync only when someone opens the review. https://docs.reviewable.io/reviews · https://docs.reviewable.io/discussions (snippet) · https://github.com/Reviewable/Reviewable/issues/14
- **Rate limits** (GitHub REST): user token 5,000/h; App installation 5,000/h rising with repos/users to 12,500 (15,000 on Enterprise Cloud); `GITHUB_TOKEN` 1,000/h per repo; secondary limits ≤80 content-creating requests/min and ≤500/h ("subject to change"). https://docs.github.com/en/rest/using-the-rest-api/rate-limits-for-the-rest-api
- **Comment identity**: an installation token attributes actions to the app; a user access token attributes them to the person and limits the app to what that person could do. https://docs.github.com/en/apps/creating-github-apps/authenticating-with-a-github-app/about-authentication-with-a-github-app

## 8. Agents as reviewers and fixers
- **Devin** answers comments on PRs its session is working on, as long as the session isn't archived; `/devin <prompt>` or `/devin review` on any PR; an admin can forward comments only from people with access to the session. https://docs.devin.ai/integrations/gh (snippet)
- Devin's "Responding to bots" setting (none / all / allowlist) carries a warning: a review bot and Devin can **loop indefinitely**. Devin can autofix comments from Devin Review and other review bots. https://docs.devin.ai/product-guides/bot-comment-settings (snippet) · https://cognition.com/blog/closing-the-agent-loop-devin-autofixes-review-comments
- **Cursor Bugbot** reviews every PR update (or `bugbot run`), as the Cursor GitHub App with a check; **Autofix** starts a cloud agent and pushes to a new branch (recommended) or the PR branch, **capped at 3 attempts per PR** to prevent loops; on stacked PRs it uses a new branch and `@cursor push <sha>`. https://cursor.com/docs/bugbot (snippet)
- Bugbot doesn't approve; Cursor's separate approval agents can request reviewers or approve, waiting for Bugbot findings. (third-party) https://docs.arantic.com/cursor/review
- **CodeRabbit** "Automatic Approvals" (off by default): requests changes for blocking findings and **approves** when its threads are resolved, its checks pass and HEAD hasn't moved; never merges; `allow_author_approval: false` blocks authors approving their own via command. https://docs.coderabbit.ai/pr-reviews/request-changes-workflow (snippet)
- CodeRabbit **Autofix** (`@coderabbitai autofix`) keeps fixing findings, failing CI and conflicts and pushes without per-patch approval; commits list the user as author with `Co-authored-by: coderabbitai[bot]`, or run as the installation. https://docs.coderabbit.ai/code/deliver-changes · https://docs.coderabbit.ai/reference/review-commands (snippet)
- **Linear coding sessions** (Jun 2026): assign an issue to Linear (Claude Code or Codex) in a cloud sandbox; it returns a diff for review; feedback iterates in the same thread; inline feedback can be "sent to agent"; agents can re-run failed Actions. https://linear.app/changelog/2026-06-11-coding-sessions · https://linear.app/changelog/2026-07-30-coding-sessions-on-mobile · https://linear.app/changelog/2026-11-04-mobile-diffs (snippet)
- Who approves, common pattern: agents push fixes, **people approve**: Copilot can't approve its own PRs and the asker's approval doesn't count; Bugbot and Graphite Agent comment only; CodeRabbit and Copilot code review approve only when an admin turns it on, and their approval is dismissed by a new push.
