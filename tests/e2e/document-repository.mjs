// Documents from a repository, end to end (writing together, slice 2): two people signed in through Dex, the GitHub stand-in
// (tests/live/github-standin.mjs: real bare repositories behind GitHub's contents, branches, refs and pulls APIs) and a scratch server.
// The demo: Alex connects lumen-labs on GitHub and makes Checkout app with lumen-labs/checkout-app as its repository; Rosa joins it → in a thread
// in #checkout-app, Rosa opens src/checkout/split.ts on rosa/split-payments ("Open a document", a file in a repository) and Alex opens its card
// → both write in it → someone pushes a change to the same file on the branch: Check sources notes it, the document says "Changed on
// rosa/split-payments", shows the change, and Commit to branch waits → Rosa brings it in (both changes are there) and commits: the branch has
// the document's text, a commit by CoWork naming Rosa and Alex (Co-authored-by) → README.md on main, the default branch, commits to the
// thread's own branch and opens a pull request into main (decision 12). Screenshots dark and light, a phone, and a recording of Rosa's view.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 node tests/e2e/document-repository.mjs
//   PORT (default 5885), SHOTS_DIR (default docs/screens/writing-together/), VIDEO_DIR, COWORK_CONFIGURATION; build web/ and the server first.
import { launch, person, expect, ok, setUp, ssoJoin } from '../live/lib.mjs'
import { scratch, REPO } from './scratch.mjs'
import { startGitHubStandIn, seedRepository } from '../live/github-standin.mjs'
import { mkdirSync, readFileSync, renameSync, readdirSync, writeFileSync } from 'node:fs'
import { execFileSync } from 'node:child_process'

const cw = scratch('document-repository', 5885)
const { BASE } = cw
const SHOTS = (process.env.SHOTS_DIR ?? `${REPO}/docs/screens/writing-together/`).replace(/\/?$/, '/')
const VIDEO = process.env.VIDEO_DIR
mkdirSync(SHOTS, { recursive: true })
const clean = (t) => (t ?? '').replace(/\s+/g, ' ').trim()
const SPLIT = 'export function split(total: number, first: number) {\n  return [first, total - first]\n}\n'

// lumen-labs/checkout-app, with split.ts on main and on Rosa's branch
const github = await startGitHubStandIn({ dir: `${cw.DIR}/github`, setupUrl: `${BASE}/api/connections/callback` })
const bare = seedRepository(`${cw.DIR}/github`, 'checkout-app', { 'README.md': '# checkout-app\n\nThe shop\'s checkout.\n', 'src/checkout/split.ts': SPLIT })
execFileSync('git', ['branch', 'rosa/split-payments', 'main'], { cwd: bare })
/** Someone pushes a change to a file on a branch, outside CoWork (a clone, a commit, a push into the bare repository). */
function pushOutside(branch, path, text) {
  const work = `${cw.DIR}/github/outside-${Date.now()}`
  const env = { ...process.env, GIT_AUTHOR_NAME: 'Sam', GIT_AUTHOR_EMAIL: 'sam@lumen.example', GIT_COMMITTER_NAME: 'Sam', GIT_COMMITTER_EMAIL: 'sam@lumen.example' }
  execFileSync('git', ['clone', '-q', '-b', branch, bare, work], { env })
  writeFileSync(`${work}/${path}`, text)
  execFileSync('git', ['commit', '-qam', 'Round the cent'], { cwd: work, env })
  execFileSync('git', ['push', '-q', 'origin', branch], { cwd: work, env })
}
const onBranch = (branch, path) => execFileSync('git', ['show', `${branch}:${path}`], { cwd: bare }).toString()

const browser = await launch()
const R = await person(browser, VIDEO ? { recordVideo: { dir: VIDEO, size: { width: 1440, height: 860 } } } : {})
const A = await person(browser)
const r = R.page, a = A.page
const canvas = '[data-testid=canvas]'
const code = `${canvas} [data-testid=document-code]`
const shot = (p, name) => p.screenshot({ path: `${SHOTS}${name}.png` })
const api = (p, method, path, body) => p.evaluate(async ([m, u, b]) => { const res = await fetch(`/api${u}`, { method: m, headers: { 'Content-Type': 'application/json' }, body: b ? JSON.stringify(b) : undefined }); return { status: res.status, body: await res.json().catch(() => null) } }, [method, path, body])
const pause = (p, ms) => p.waitForTimeout(ms)

let passed = false
try {
  await cw.startServer({ COWORK_GITHUB__APIURL: github.url, COWORK_GITHUB__WEBURL: github.url })

  // --- Alex sets up Lumen Labs and connects lumen-labs on GitHub; Rosa joins; Checkout app has lumen-labs/checkout-app ---
  await a.goto(BASE); await setUp(a, 'alex', 'Alex')
  const invite = (await api(a, 'POST', '/invites', {})).body.code
  await r.goto(`${BASE}/invite/${invite}`); await ssoJoin(r, 'rosa', 'Rosa'); await r.waitForSelector('[data-channel=general]')
  await api(a, 'PUT', '/connections/kinds/github', { settings: { appId: '4242', appName: 'cowork-lumen' }, secret: readFileSync(`${cw.DIR}/github/app.pem`, 'utf8') })
  await a.goto(`${BASE}/api/connections/github/authorize`); await a.click('#install')
  await a.waitForSelector('[data-testid=connection-added]'); await a.keyboard.press('Escape')
  const rosaId = cw.sql("select id from members where handle='rosa'")[0][0]
  const project = await api(a, 'POST', '/projects', { name: 'Checkout app', about: 'Cart and payment', memberIds: [rosaId],
    folder: { kind: 'repository', name: 'checkout-app', url: 'https://github.com/lumen-labs/checkout-app.git', branch: 'main' }, channels: [{ name: 'checkout-app', kind: 'text' }] })
  expect(project.status < 300, `Alex connected lumen-labs on GitHub (the stand-in) and made Checkout app with lumen-labs/checkout-app; Rosa joined (${project.status})`)

  // --- a thread in #checkout-app; Rosa opens split.ts on her branch ---
  const channel = cw.sql("select id from channels where name='checkout-app'")[0][0]
  const root = (await api(a, 'POST', `/channels/${channel}/posts`, { body: 'Split payments: the cent rounding needs a fix', clientId: 'e2e-root' })).body.id
  await api(r, 'POST', `/channels/${channel}/posts`, { body: 'I\'ll open split.ts and we can fix it together.', threadId: root, clientId: 'e2e-reply' })
  for (const p of [r, a]) { await p.goto(`${BASE}/c/${channel}/threads/${root}`); await p.waitForSelector('[data-testid=thread-view]') }
  await r.click('[data-testid=thread-view] [data-testid=thread-more]'); await r.click('[data-testid=open-a-document]')
  await r.click('[data-testid=open-document-repository]')
  await r.fill('[data-testid=open-document-branch]', 'rosa/split-payments'); await r.fill('[data-testid=open-document-path]', 'src/checkout/split.ts')
  await shot(r, 'repository-open-dark')
  await r.click('[data-testid=open-document-open]')
  await r.waitForSelector(`${code}:has-text("export function split")`)
  expect(clean(await r.textContent(`${canvas} [data-testid=canvas-byline]`)) === 'checkout-app · rosa/split-payments', 'Rosa opens src/checkout/split.ts on rosa/split-payments: "checkout-app · rosa/split-payments"')
  const doc = cw.sql(`select id from canvases where kind='document'`)[0][0]
  await a.click(`[data-testid=thread-view] [data-testid=canvas-card][data-canvas="${doc}"] [data-testid=canvas-card-open]`).catch(() => {})
  await a.waitForSelector(`${code}:has-text("export function split")`)

  // --- both write in it ---
  await r.click(`${code} .cm-line:text-is("}")`); await r.keyboard.press('End'); await r.keyboard.type('\n// the first card takes the odd cent', { delay: 15 })
  await a.click(`${code} .cm-line:has-text("export function")`); await a.keyboard.press('Home'); await a.keyboard.type('/** Splits an order between two cards. */\n', { delay: 15 })
  await r.waitForSelector(`${code}:has-text("Splits an order between two cards")`); await a.waitForSelector(`${code}:has-text("odd cent")`)
  ok('Rosa and Alex write in it at once')

  // --- a change pushed to the branch outside CoWork ---
  pushOutside('rosa/split-payments', 'src/checkout/split.ts', SPLIT.replace('return [first, total - first]', 'return [first, Math.round((total - first) * 100) / 100]'))
  await api(r, 'POST', `/canvases/${doc}/source/check`)                 // Check sources runs every 30 s; asked now so the check doesn't wait
  for (const p of [r, a]) await p.waitForSelector(`${canvas} [data-testid=document-source-changed]:has-text("Changed on rosa/split-payments")`)
  await r.click(`${canvas} [data-testid=document-source-show]`)
  await r.waitForSelector(`${canvas} [data-testid=document-source-diff]:has-text("Math.round")`)
  expect(await r.isDisabled(`${canvas} [data-testid=document-source-commit]`), 'Sam pushes a change to split.ts on the branch: both see "Changed on rosa/split-payments", the change, and Commit to branch waits')
  await pause(r, 600); await shot(r, 'repository-changed-dark')
  await r.click(`${canvas} [data-testid=document-source-bring-in]`)
  await r.waitForSelector(`${canvas} [data-testid=document-source-changed]`, { state: 'detached' })
  await a.waitForSelector(`${code}:has-text("Math.round")`)
  const merged = clean(await r.textContent(code))
  expect(merged.includes('Math.round') && merged.includes('Splits an order') && merged.includes('odd cent'), 'Rosa brings it in: the change on the branch and both their edits are all there')

  // --- Commit to branch ---
  await r.click(`${canvas} [data-testid=document-source-commit]`)
  await r.waitForSelector('[data-testid=toast]:has-text("Committed")')
  const there = onBranch('rosa/split-payments', 'src/checkout/split.ts')
  const message = execFileSync('git', ['log', '-1', '--format=%B', 'rosa/split-payments'], { cwd: bare }).toString()
  expect(there.includes('Math.round') && there.includes('odd cent') && message.includes('Co-authored-by: Rosa <rosa@users.cowork.invalid>') && message.includes('Co-authored-by: Alex <alex@users.cowork.invalid>'),
    `Rosa commits to rosa/split-payments: the branch has the document's text, in a commit naming Rosa and Alex ("${message.split('\n')[0]}")`)
  await pause(r, 800); await shot(r, 'repository-committed-dark')

  // --- README.md on main, the default branch: the thread's own branch and a pull request into main ---
  await r.click(`${canvas} [data-testid=canvas-open-document]`)
  await r.click('[data-testid=open-document-repository]'); await r.fill('[data-testid=open-document-path]', 'README.md')
  await r.click('[data-testid=open-document-open]')
  await r.waitForSelector(`${canvas} [data-testid=document-rich] h1:has-text("checkout-app")`)
  await r.click(`${canvas} [data-testid=document-rich] p:has-text("The shop")`); await r.keyboard.press('End'); await r.keyboard.type(' Two cards can share one order.', { delay: 15 })
  await r.click(`${canvas} [data-testid=document-source-commit]`)
  await r.waitForSelector('[data-testid=toast]:has-text("opened pull request")')
  const pr = github.pulls.at(-1)
  expect(pr?.base === 'main' && pr.head === `cowork/${root}` && onBranch(`cowork/${root}`, 'README.md').includes('Two cards can share one order.') && !onBranch('main', 'README.md').includes('Two cards'),
    `README.md on main (the default branch) commits to cowork/${root} and opens pull request #${pr?.number} into main; main is unchanged`)
  await pause(r, 800); await shot(r, 'repository-pull-request-dark')

  // --- light, and a phone ---
  await a.evaluate(t => localStorage.setItem('weave:theme', t), 'light'); await a.goto(`${BASE}/c/${channel}/threads/${root}?canvas=${doc}`)
  await a.waitForSelector(`${code}:has-text("Math.round")`); await pause(a, 500); await shot(a, 'repository-light')
  await a.setViewportSize({ width: 390, height: 844 }); await a.reload(); await a.waitForSelector(`${code}:has-text("Math.round")`); await pause(a, 500); await shot(a, 'repository-phone-light')
  ok('the same in light, and on a phone')
  passed = true
} catch (e) {
  console.log(e.message)
  for (const [p, n] of [[r, 'rosa'], [a, 'alex']]) await p.screenshot({ path: `${SHOTS}failed-${n}.png` }).catch(() => {})
  console.log('server:\n' + cw.tail(cw.server, 40))
} finally {
  await R.ctx.close(); await A.ctx.close()
  if (VIDEO) { const f = readdirSync(VIDEO).find(x => x.endsWith('.webm') && x !== 'document-repository.webm'); if (f) renameSync(`${VIDEO}/${f}`, `${VIDEO}/document-repository.webm`) }
  await browser.close(); await github.close(); await cw.stop()
}
console.log(passed ? 'PASSED' : 'FAILED')
process.exit(passed ? 0 : 1)
