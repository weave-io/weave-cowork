// Connecting a kind (Linear, later Google) on a machine where nobody can use a browser window: the paste route (docs/connections-linear.md,
// section 4). The check asks CoWork for the provider's authorize URL without following it and prints it; a person opens it in their own browser
// and authorizes; the provider sends that browser to CoWork's callback on 127.0.0.1, which their browser can't load; they copy that whole
// address into CALLBACK_FILE, and the check opens it in the admin's browser context (the callback needs the admin's sign-in and the state
// CoWork made). The authorize URL holds only the client id and the state; the callback's code is never printed.
import { existsSync, readFileSync, rmSync } from 'node:fs'
import { tmpdir } from 'node:os'

/** Where the person pastes the callback: CALLBACK_FILE, or $TMPDIR/cowork-callback-<port>.url. */
export const callbackFile = (base) => process.env.CALLBACK_FILE ?? `${process.env.TMPDIR || tmpdir()}/cowork-callback-${new URL(base).port}.url`

/** The marker the authorize URL is printed after, on a line of its own (a script playing the person reads it). */
export const AUTHORIZE_MARKER = 'Open this address in your own browser:'

/**
 * Connects `kind` as the admin signed in on `page` through the paste route, and returns once the admin's page is on CoWork after the callback.
 * The caller then waits for CoWork's "… is connected" as it would after a browser window.
 */
export async function connectByPaste(page, base, kind, { file = callbackFile(base), timeout = 15 * 60000 } = {}) {
  const to = await page.request.get(`${base}/api/connections/${kind}/authorize`, { maxRedirects: 0 })
  const authorize = to.headers().location
  if (to.status() < 300 || to.status() >= 400 || !authorize) throw new Error(`FAILED: CoWork didn't send ${kind}'s authorize page (${to.status()})`)
  const callback = `${base}/api/connections/callback`
  rmSync(file, { force: true })                                  // a stale paste from an earlier run carries a state that's no longer this one
  console.log([
    '',
    `  Connecting ${kind} by pasting the callback (no browser window on this machine).`,
    `  1. ${AUTHORIZE_MARKER}`,
    '',
    authorize,
    '',
    '  2. Sign in there if asked, and authorize CoWork.',
    `  3. Your browser then fails to load an address starting with ${callback}?… That is expected.`,
    '     Copy that whole address from the address bar into this file (one line):',
    '',
    `     ${file}`,
    '',
    `     for example: xclip -o > ${file}   or   cat > ${file}   (paste, Enter, Ctrl-D)`,
    `  Waiting up to ${Math.round(timeout / 60000)} minutes for it …`,
    '',
  ].join('\n'))
  const end = Date.now() + timeout
  let warned = ''
  for (;;) {
    const pasted = existsSync(file) ? readFileSync(file, 'utf8').trim().replace(/^['"<]|['">]$/g, '') : ''
    if (pasted.startsWith(callback + '?')) {
      rmSync(file, { force: true })                              // it holds a code: gone as soon as it's read
      await page.goto(pasted)
      console.log(`  Got the callback; ${kind} goes on connecting in the admin's browser.`)
      return
    }
    if (pasted && warned !== pasted) {                           // never echo it: it may hold a code
      warned = pasted
      console.log(`  ${file} doesn't hold an address starting with ${callback}?… yet; paste the whole address again.`)
    }
    if (Date.now() > end) throw new Error(`FAILED: timed out waiting for the callback address in ${file}`)
    await new Promise(r => setTimeout(r, 1000))
  }
}
