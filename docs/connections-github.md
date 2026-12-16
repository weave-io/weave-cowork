# Connecting GitHub, and the check against the real GitHub

CoWork connects to GitHub as the company, through a GitHub App the company makes once and installs on its
organisation (Connections, decided 13 December 2026). Agents act through it as CoWork: the git proxy adds an
installation token for one repository, valid for an hour, to each fetch and push; a sandbox never holds one. The app's
private key stays on the server, encrypted under the server's key ring.

The live checks run against a stand-in for GitHub on the dev machine (`tests/live/github-standin.mjs`). This page is
for the check against the real GitHub, with a throwaway organisation and app made for it. It needs a person with a
GitHub account; nothing here is done by an agent.

## 1. A throwaway organisation and repository

1. On GitHub, open **Your organizations → New organization** (github.com/account/organizations/new) and pick the
   **Free** plan.
2. Name it something invented and clearly a test, for example `lumen-labs-cowork-test`. It's yours alone.
3. In it, make a **private** repository named `checkout-app`, with a README, so it has a `main` branch.
4. Add the file the check's agent fixes, `src/refunds.ts`, on `main`:

   ```ts
   // A refund rounds the total once, not each line.
   export function refundTotal(lines: number[]): number {
     return Math.round(lines.reduce((a, b) => a + b, 0) * 100) / 100
   }
   ```

5. Add a second repository, `design-notes` (a README is enough): the check adds it to the project from the
   company's connection.

## 2. The GitHub App

In the organisation: **Settings → Developer settings → GitHub Apps → New GitHub App**.

| Field | What to put |
|-------|-------------|
| GitHub App name | anything unique on GitHub, for example `CoWork Lumen Test`. Its address becomes github.com/apps/`<name>`: that `<name>` is the **app name** CoWork asks for (`cowork-lumen-test`). |
| Homepage URL | your CoWork server's address, for example `http://127.0.0.1:5886` |
| Callback URL | leave empty, and leave **Request user authorization (OAuth) during installation** unticked |
| Setup URL | `<your CoWork address>/api/connections/callback`, for example `http://127.0.0.1:5886/api/connections/callback`, and tick **Redirect on update**. CoWork's Connections dialog shows this address too. A local address works: GitHub sends the browser there, not a request of its own. |
| Webhook | untick **Active**: CoWork doesn't use webhooks |
| Repository permissions | **Contents: Read and write**. **Issues: Read and write** and **Pull requests: Read and write** (documents: an issue written together and saved back, a commit to a default or protected branch as a pull request). **Metadata: Read-only** (GitHub adds it). Nothing else. |
| Where can this GitHub App be installed? | **Only on this account** |

Press **Create GitHub App**. On the app's page:

- note the **App ID** (a number, under About);
- under **Private keys**, press **Generate a private key**: GitHub downloads a `.pem` file. Keep it somewhere only you
  can read (`chmod 600`), and delete it once the check is done.

## 3. Where the app's details go

Nowhere in configuration: an admin enters them in CoWork, once.

1. Start CoWork without `COWORK_GITHUB__APIURL` and `COWORK_GITHUB__WEBURL` (they default to `https://api.github.com`
   and `https://github.com`; set them only for GitHub Enterprise Server or the stand-in).
2. Sign in as the admin, open the server menu → **Connections → Connect a service → GitHub**.
3. Enter the **App ID**, the **App name** (as in github.com/apps/`<name>`) and paste the whole **private key** file,
   from `-----BEGIN` to `-----END`. Press **Save and install on GitHub**.
4. On GitHub, pick the test organisation, choose **Only select repositories → checkout-app and design-notes**, and press **Install**.
   GitHub sends you back to CoWork, which says **GitHub is connected** and how many repositories it reaches.

The private key is encrypted in the server's secrets (like the model provider's key) and is never in an event or a
sandbox. Back up the key ring with the database, kept apart from it (docs/self-hosting.md).

## 4. Running the real check

The end-to-end check of git on demand, `tests/live/git-on-demand.mjs`, runs against the stand-in by default. Against
the real GitHub it sets the app up from these variables and connects the installation you made in step 3. GitHub's
install page needs you signed in, so the check gives CoWork's connect callback that installation, and CoWork checks
it with GitHub, as it would after the install page. It then uses your organisation and repository instead of the
stand-in's.

- `GITHUB_INSTALLATION_ID` is in the address of the installation's page: the organisation's **Settings → GitHub Apps →
  Configure** opens github.com/organizations/`<org>`/settings/installations/`<id>`.
- The check needs what every live check needs (AGENTS.md, the dev machine): Dex for sign-in, rootless podman with
  gVisor, a sandbox image with this checkout's runner (`TAG=cowork-sandbox-opencode:aod CTX=$HOME/.cache/cowork-aod-sandbox-build
  deploy/sandbox/build.sh`, then `COWORK_SANDBOX_IMAGE=cowork-sandbox-opencode:aod`), and the GitHub Copilot sign-in
  for the model.

```sh
GITHUB=real \
GITHUB_APP_ID=123456 GITHUB_APP_NAME=cowork-lumen-test GITHUB_APP_KEY=$HOME/secrets/cowork-lumen-test.pem \
GITHUB_INSTALLATION_ID=7654321 GITHUB_ORG=lumen-labs-cowork-test GITHUB_REPO=checkout-app \
COWORK_SANDBOX_IMAGE=cowork-sandbox-opencode:aod \
PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/live/git-on-demand.mjs
```

The server listens on port 5885 unless `PORT` says otherwise. Afterwards, look at the repository on GitHub. The branch
`cowork/<thread>` is there, pushed by the app (`<app name>[bot]`), and its commit names the person who asked as
co-author. Their address in that line is made from their CoWork handle (`rosa@users.cowork.invalid`), never their
sign-in's email, so GitHub shows the name without linking an account.

## 5. Cleaning up

Delete the branch the check pushed, uninstall the app from the organisation (**Settings → GitHub Apps → Configure →
Uninstall**), delete the app's private key on GitHub and on disk, and, when you no longer need them, the app and the
organisation.
