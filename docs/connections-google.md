# Connecting Google Docs, and the check against the real Google

Google Docs is a connection package an admin installs (`examples/connection-packages/google-docs`, its README says how
it works). CoWork connects as **CoWork's own account in the company's Google Workspace**, never a person's login
(decision 5, 15 December 2026). Agents reach Google's Docs and Drive MCP servers through CoWork's tool gateway, which
places each call that names a file by asking Drive which shared drive it's in first (a lookup), checks the task's access
to that shared drive, and adds a short-lived token on the way out. A sandbox never holds one.

The live check runs against a stand-in for Google by default (`tests/live/google-standin.mjs`). This page is for the
check against the real Google. It also settles what the package's lookup rests on and nobody has tried yet:
- that `get_file_metadata` gives a file in a shared drive its `sharedDriveId`, and none to a file outside every shared drive;
- that Google's MCP servers take the token.

## 1. What to make in Google

1. **CoWork's account:** a user in the Workspace for CoWork (for example `cowork@<your domain>`), not anyone's own.
2. **A shared drive** with a Google Doc in it, and CoWork's account a member of the drive. Note the drive's name as Google
   shows it (`GOOGLE_SHARED_DRIVE`), and the Doc's link (`GOOGLE_SHARED_DOC`).
3. **A Google Doc in no shared drive** (in someone's My Drive), shared with CoWork's account. Note its link
   (`GOOGLE_OTHER_DOC`).
4. **An OAuth client** in a Google Cloud project of the Workspace:
   - **APIs & Services → Credentials → Create credentials → OAuth client ID**, of type **Web application**;
   - its **Authorized redirect URI** exactly `http://127.0.0.1:5888/api/connections/callback` (or the `PORT` you run on);
   - turn on the **Google Drive API** and the **Google Docs API** in the project, and their MCP servers if the console
     lists them separately;
   - an OAuth consent screen of type **Internal** (only the Workspace's users), with the scopes `openid`, `email`,
     `…/auth/drive` and `…/auth/documents`.

   Note its client ID (`GOOGLE_CLIENT_ID`) and secret (`GOOGLE_CLIENT_SECRET`). Keep the secret where only you can read it.

## 2. Running the real check

It needs what every live check needs (AGENTS.md, the dev machine):
- Dex for sign-in, and rootless podman with gVisor;
- a sandbox image with this checkout's runner (`COWORK_SANDBOX_IMAGE`);
- the web app and the Release server and runner built;
- the GitHub Copilot sign-in, for the model.

Signing in uses the paste route on a headless machine (`tests/live/connect-by-paste.mjs`, as for Linear):
1. The check prints Google's authorize address.
2. You open it in your own browser and sign in **as CoWork's account**.
3. Google sends your browser to `http://127.0.0.1:5888/api/connections/callback?…`, which it can't load. Copy that whole
   address into the file the check names (`$TMPDIR/cowork-callback-5888.url` by default).

On a machine with a display, `HEADED=1` opens a window instead.

```sh
GOOGLE=real \
GOOGLE_CLIENT_ID=….apps.googleusercontent.com GOOGLE_CLIENT_SECRET=… \
GOOGLE_SHARED_DOC='https://docs.google.com/document/d/<id>/edit' GOOGLE_SHARED_DRIVE='<the shared drive's name>' \
GOOGLE_OTHER_DOC='https://docs.google.com/document/d/<id>/edit' \
COWORK_SANDBOX_IMAGE=cowork-sandbox-opencode:<tag> \
PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/live/google-docs.mjs
```

builder reads both Docs. The first is placed in your shared drive by the lookup and read on the project's standing
access; the second is account-wide, so Rosa is asked. Nothing is written to Google unless you add `GOOGLE_WRITE=1`: then
builder also inserts one sentence at the start of `GOOGLE_SHARED_DOC`, after Rosa allows it.

If the check fails at the lookup (the read isn't placed in your shared drive), the facts differ from Google's published
schema. Change the package's declaration as its README says.

## 3. Cleaning up

Remove the sentence if you let it write, delete the OAuth client (which revokes its tokens), and remove CoWork's
account from the shared drive when you no longer need it.
