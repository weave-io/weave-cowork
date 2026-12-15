# Services: CI and deploy jobs that post as themselves

A **service** (Identity) is a caller that is neither a person nor an agent, such as *checkout-app CI*. An admin adds it
under **Server settings › Services** (the server menu → **Services**): which OIDC issuer it trusts, which claims a
token must carry, and the channels it may post in. Its job then posts with its own short-lived OIDC token, which its
CI system hands out for that job alone. CoWork stores no secret for it, and nothing goes in the repository.

Everyone else can open **Services** from the server menu too, read only ("Only admins manage services"): they see the
services that may post in channels they can see, what each trusts and which of those channels it posts in. Recent
sign-ins stay with admins, since a refusal names repositories and refs.

A service may post in the channels an admin named, and do nothing else. It isn't a member: it can't be mentioned or
given work, and it isn't in member lists, @-autocomplete or grants. A channel's member list shows it apart, under
"Services — 1 · posts only". An @-mention in its post starts no agent (that is for automations, later).

Agreed with the user on 15 December 2026 (`ideas/automations/`, unknown 5, slice 5; the prototype is
`mockups/cowork/automations.html`, steps 1 and 2).

## What a token must say

A job posts to `POST /api/services/posts` with `Authorization: Bearer <token>` and `{ "channel": "deploys", "body": "…",
"clientId": "8813-1-4f2c9e1a0b7d3e55" }`. The client id is optional (64 characters at most); as for people's posts, the
same client id from the same service is the same post, so a retried job posts once and gets the first answer (`409` if
it was sent to another channel, `410` if the post was deleted).
CoWork:

1. reads the token's issuer and finds the services that trust it (none: `401`);
2. checks its signature against the keys the issuer publishes (its `/.well-known/openid-configuration`, then its
   `jwks_uri`; cached, and read again at most once a minute when a token names a key CoWork hasn't seen), and that
   it hasn't expired (`401` otherwise);
3. finds the service whose **audience** (this server's own address, by default the one the admin's browser used) and
   every **claim** it names match: any of repository, ref, workflow, environment and sub;
4. checks that the channel is one the service may post in, and posts an ordinary `MessagePosted` with the service as
   the author. Its post says which job it came from: "from deploy.yml on main".

A token that nearly matches a service (from its issuer, with at least one of its claims) but is still refused, such as
a pull request's run whose ref is `refs/pull/88/merge`, is answered `403` with the reason and recorded as
`ServiceRefused` for the admin to read under **Recent sign-ins**. The token itself is never recorded. A token nobody
could match (another issuer, a forged signature, an expired one) is answered `401` and not recorded, so strangers
can't fill the log.

Always name at least one claim besides the audience: anyone can ask a public CI issuer for a token with your server's
audience. Match the repository *and* the ref (or the environment) for a deploy job, so a pull request's run, which
anyone who opens a pull request can change, never posts.

## Presets

A preset says which claim in an issuer's tokens holds each thing a service can match. Presets are data
(`src/CoWork.Server/Identity/service-presets.json`), not code: the server knows no issuer by name.

| Preset | Issuer | repository | ref | workflow | environment | sub |
|--------|--------|------------|-----|----------|-------------|-----|
| GitHub Actions | `https://token.actions.githubusercontent.com` | `repository` | `ref` (`refs/heads/main`) | the file in `workflow_ref` (`deploy.yml`) | `environment` | |
| GitLab CI | `https://gitlab.com`, or your instance | `project_path` | `ref` (`main`) | the file in `ci_config_ref_uri` | `environment` | |
| Forgejo Actions | your instance's `/api/actions` | `repository` | `ref` | the file in `workflow_ref` | `environment` | |
| A Kubernetes service account | your cluster's service account issuer | | | | | `sub` (`system:serviceaccount:deploys:checkout-deployer`) |
| Any OIDC issuer | yours | `repository` | `ref` | `workflow` | `environment` | `sub` |

The issuer is an `https` address. Plain `http` is allowed only on the server's own machine (development and the live
check), as for sign-in.

Only "any OIDC issuer" has been checked end to end against a real token (`tests/live/services.mjs`, with an issuer of
its own); the GitHub Actions preset's claims are checked in the server's tests with a token shaped like GitHub's.

## Posting from a job: `cowork-post`

[`deploy/cowork-post.sh`](../deploy/cowork-post.sh) is a small script (bash and curl) a job runs:

```sh
cowork-post --server https://cowork.lumen.dev --channel deploys "Deployed checkout-app $SHA to production"
```

It finds the token itself: `--token`, `--token-file`, `$COWORK_TOKEN`, or, on a runner that hands tokens out to a job
(a repository host's workflow with `id-token: write`), one it asks for with the server's address as the audience.
`$COWORK_URL` and `$COWORK_CHANNEL` can stand in for `--server` and `--channel`. In a CI run it sends a client id made
of the run's id, its attempt and a hash of the channel and text (`$COWORK_RUN_ID`/`$COWORK_RUN_ATTEMPT`, else the
runner's own), and then retries a failed connection safely; `--client-id` sets one yourself. It exits 0 with "Posted in #deploys.",
or 1 with what the server said.

### GitHub Actions

```yaml
jobs:
  deploy:
    runs-on: ubuntu-latest
    permissions:
      id-token: write          # lets the job ask for its own OIDC token
      contents: read
    steps:
      - uses: actions/checkout@v4
      - run: ./deploy.sh
      - name: Tell #deploys
        if: always()
        env:
          COWORK_URL: https://cowork.lumen.dev
        run: |
          status=${{ job.status }}
          ./tools/cowork-post.sh --channel deploys "Deploy of checkout-app \`${GITHUB_SHA::7}\` to production: $status"
```

In CoWork, add a service from the **GitHub Actions** preset with repository `lumen/checkout-app`, ref
`refs/heads/main`, workflow `deploy.yml`, and #deploys.

### GitLab CI

```yaml
deploy:
  id_tokens:
    COWORK_TOKEN:
      aud: https://cowork.lumen.dev
  variables:
    COWORK_URL: https://cowork.lumen.dev
  script:
    - ./deploy.sh
    - ./tools/cowork-post.sh --channel deploys "Deployed checkout-app $CI_COMMIT_SHORT_SHA to production"
```

### Without the script (curl)

```sh
curl -fsS -X POST "https://cowork.lumen.dev/api/services/posts" \
  -H "Authorization: Bearer $OIDC_TOKEN" -H 'Content-Type: application/json' \
  -d '{"channel":"deploys","body":"Deployed checkout-app 7b41e0d to staging"}'
```

## What it records

| Event | Stream | When |
|-------|--------|------|
| `ServiceAdded`, `ServiceChanged` | `service-{id}` | an admin adds or changes one: its name, preset, issuer, audience, claims and channels |
| `ServiceRemoved` | `service-{id}` | an admin removes one; its posts stay, by it |
| `MessagePosted` | `channel-{id}` | a post, with the service as the author and what its token said about the job (`service`: run, ref, workflow …) |
| `ServiceRefused` | `service-{id}` | a refusal, with the reason and what the token said about the job; never the token |

A post's author is a row in `members` (posts reference it), of kind `service`, with a handle no person or agent can
have. `Q.MemberSelect` selects people and agents only, so nothing that lists, resolves or adds members sees it.

## Checking it

- Server tests: `dotnet test tests/CoWork.Server.Tests --filter "FullyQualifiedName~Identity.Service"` (a fake issuer in
  the test process signs RS256 tokens and serves discovery and keys).
- Live check: build the server and the web app, then
  `PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/live/services.mjs` (ports 5886 and 5887, Dex for
  sign-in). It runs `deploy/cowork-post.sh` with tokens from a small issuer of its own.
