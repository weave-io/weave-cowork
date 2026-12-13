// Git on demand, end to end (access on demand, slice 3; the demo sentence): "In Checkout app, Rosa asks builder (a team agent in a sandbox)
// to fix something in lumen-labs/checkout-app. The thread starts with an empty workspace. builder asks for write access to the repository,
// Rosa allows it for this task, and builder clones and pushes cowork/<thread> with plain git. The sandbox never holds a repository
// credential, and the access ends when the thread is resolved."
// The world of connections-world.mjs: a real server, the GitHub stand-in (or the real GitHub, GITHUB=real: docs/connections-github.md), a
// real pool under gVisor and real OpenCode 2.4.1 in the sandbox image (build one with this checkout's runner, see connections-world.mjs).
// First Alex, a lead, gives Checkout app a repository from the company's connections and turns "Start threads with it" off; Rosa, a
// contributor, can't change it. Starts its own server (default port 5885) in ~/.cache/cowork-git-on-demand.
//   node tests/live/git-on-demand.mjs        (screenshots go to docs/screens/access-on-demand/)
import { expect, ok } from './lib.mjs'
import { lumenLabsWorld } from './connections-world.mjs'
import { execFileSync } from 'node:child_process'
import { homedir } from 'node:os'

const SHOTS = process.env.SHOTS_DIR ?? new URL('../../docs/screens/access-on-demand/', import.meta.url).pathname
const LONG = 300000
const DIR = `${homedir()}/.cache/cowork-git-on-demand`
const clean = (x) => (x ?? '').replace(/\s+/g, ' ').trim()
const w = await lumenLabsWorld({
  dir: DIR, port: process.env.PORT ?? '5885', shots: SHOTS,
  instructions: 'You are builder. You work on repositories with plain git in your working directory; you hold no credential and need none. ' +
    'Before you clone a repository you will push to, ask for write access with cowork_request_access({ resource, level: "write", why }). If CoWork asked someone, ' +
    'reply in one short sentence and end your turn: you get a message when they answer. Once you have access: git clone https://github.com/<owner>/<repo>, make the change, ' +
    'commit it with the Co-authored-by line CoWork gave you at the end of the message, and push it to the branch CoWork named: git push origin HEAD:<that branch>. ' +
    'Then say in two sentences what you changed and where you pushed it, and stop. Only when someone tells you the work is done, call cowork_resolve_thread with a one-line summary.',
})
const { sql, until, a, r, snap, channelId, projectId, org } = w
const repo = process.env.GITHUB_REPO ?? 'checkout-app'
const mainBefore = w.real ? null : execFileSync('git', ['--git-dir', `${DIR}/github/repos/${org}/${repo}.git`, 'rev-parse', 'main']).toString().trim()
const events = (type) => sql(`select count(*) from events where type='${type}'`)[0][0]
const panel = '[data-testid=thread-panel]'
// a shell or edit ask (OpenCode's own permission asks, not access): Rosa allows it, so the run doesn't stall on them
const allowOthers = setInterval(async () => {
  try { const b = await r.$(`${panel} [data-testid=ask-card] [data-answer]`); if (b) await b.click() } catch { /* the page moved on */ }
}, 1500)
try {
  // --- the project's repositories: Alex adds one from the company's connections and turns "Start threads with it" off ---
  await a.goto(`${w.BASE}/p/${projectId}`); await a.waitForSelector('[data-testid=folders]')
  await a.click('[data-testid=add-folder]'); await a.waitForSelector('[data-testid=repository-picker] [data-available]')
  expect(await a.locator('[data-testid=repository-picker] [data-available]').count() >= 3, 'Add a repository lists what the company\'s connection reaches')
  await a.click(`[data-testid=pick-design-notes]`)
  await a.waitForSelector(`[data-repository="${org}/design-notes"] [data-testid=starts-threads]`)
  await a.click(`[data-repository="${org}/design-notes"] [data-testid=starts-threads]`); await a.waitForSelector('[data-testid=start-saved]')
  expect(sql("select starts_threads from workspaces where name='design-notes'")[0][0] === 0, '"Start threads with it" off: RepositoryStartChanged, so threads start with an empty workspace')
  expect(clean(await a.textContent('[data-testid=network-git-note]')) === "github.com isn't needed here: repositories go through CoWork, with access per repository.", 'the network list says github.com isn\'t needed')
  await a.locator('[data-testid=folders]').scrollIntoViewIfNeeded(); await snap(a, 'project-repositories')
  await r.goto(`${w.BASE}/p/${projectId}`); await r.waitForSelector(`[data-repository="${org}/design-notes"]`)
  expect(await r.locator(`[data-repository="${org}/design-notes"] [data-testid=starts-threads][disabled]`).count() === 1 && clean(await r.textContent('[data-testid=folders] .card-head')).includes('Only a lead can change these'),
    'Rosa, a contributor, sees the repositories but can\'t change them')
  await snap(r, 'project-repositories-rosa')

  // --- Rosa asks builder to fix the refunds in lumen-labs/checkout-app ---
  await r.goto(`${w.BASE}/c/${channelId}`); await r.waitForSelector('[data-testid=channel-title]:has-text("checkout-app")')
  await r.fill('[data-testid=composer]', `@builder refunds round the whole order instead of each line. Fix refundTotal in src/refunds.ts in ${org}/${repo} (our GitHub) so it rounds each line, then commit and push your branch.`)
  await r.keyboard.press('Enter')
  const thread = await until('the thread', () => sql('select root_id from threads')[0]?.[0])
  await r.goto(`${w.BASE}/c/${channelId}/t/${thread}`)
  await until('the sandbox to start', () => sql(`select count(*) from events where type='SandboxStarted' and stream_id='thread-${thread}'`)[0][0] > 0, LONG)
  const create = sql(`select json_extract(data,'$.workspace') from events where type='SandboxRequested' and stream_id='thread-${thread}'`)[0]?.[0]
  ok(`the sandbox started${create ? ` (${create})` : ''}`)

  // --- builder asks for write access; Rosa allows it for this task (and any further access ask) ---
  let asks = 0
  await until('builder to push its branch', async () => {
    const pending = await r.$(`${panel} [data-testid=access-ask][data-status=pending] [data-answer=task]`)
    if (pending) {
      if (asks === 0) {
        expect(clean(await r.textContent(`${panel} [data-testid=access-ask][data-status=pending] [data-testid=access-ask-title]`)).startsWith(`builder wants to `), 'builder asked for access: ' + clean(await r.textContent(`${panel} [data-testid=access-ask][data-status=pending] [data-testid=access-ask-title]`)))
        await r.waitForSelector(`${panel} [data-testid=access-chip]`); await snap(r, 'git-ask-rosa')
      }
      await pending.click(); asks++
    }
    return events('BranchPushed') > 0
  }, LONG * 2)
  const pushed = sql("select json_extract(data,'$.resource'), json_extract(data,'$.branch'), json_extract(data,'$.commit'), on_behalf_of from events where type='BranchPushed'")[0]
  const slug = sql(`select slug from threads where root_id=${thread}`)[0][0]
  expect(pushed[0] === `${org}/${repo}` && pushed[1] === `cowork/${slug}`, `builder pushed ${pushed[1]} at ${pushed[2].slice(0, 7)} to ${pushed[0]}: BranchPushed`)
  expect(pushed[3] === sql("select id from members where handle='rosa'")[0][0], 'the pushed branch names Rosa as whom builder worked for')
  expect(sql("select count(*) from events where type='AccessGranted' and json_extract(data,'$.level')='write' and json_extract(data,'$.because')='asked'")[0][0] >= 1, `Rosa allowed write access for this task (${asks} ask${asks === 1 ? '' : 's'} answered)`)
  expect(sql("select count(*) from events where type='SandboxRequested' and json_extract(data,'$.workspace') like '%repository%'")[0][0] === 0, 'the thread started with an empty workspace')

  if (!w.real) {
    // the stand-in saw every git request with a good, narrowed token, and none without one: the proxy added it, the sandbox held none
    const verdicts = w.github.log.map(l => l.token)
    expect(verdicts.length > 0 && verdicts.every(v => v === 'good'), `every git request reached the stand-in with a good token for ${org}/${repo} (${verdicts.length} requests)`)
    const narrowed = [...w.github.tokens.values()].filter(t => t.repositories)
    expect(narrowed.length > 0 && narrowed.every(t => t.repositories.length === 1 && t.repositories[0] === repo), 'each token CoWork minted for git was narrowed to that one repository')
    const bare = `${DIR}/github/repos/${org}/${repo}.git`
    const message = execFileSync('git', ['--git-dir', bare, 'log', '-1', '--format=%an <%ae>%n%B', `cowork/${slug}`]).toString()
    const file = execFileSync('git', ['--git-dir', bare, 'show', `cowork/${slug}:src/refunds.ts`]).toString()
    expect(/Co-authored-by: Rosa/.test(message), 'the commit names Rosa as co-author: ' + clean(message).slice(0, 140))
    expect(file !== execFileSync('git', ['--git-dir', bare, 'show', 'main:src/refunds.ts']).toString(), 'the branch changes src/refunds.ts')
    expect(execFileSync('git', ['--git-dir', bare, 'rev-parse', 'main']).toString().trim() === mainBefore, 'main is untouched')
  }
  // inside the sandbox: no token in its environment, no credential file, and git's only rewrite is to CoWork's git proxy
  const container = w.podman('ps', '--filter', 'label=cowork.sandbox', '--format', '{{.Names}}').split('\n').find(n => n)
  if (container) {
    const env = w.podman('exec', container, 'env')
    const config = w.podman('exec', container, 'git', 'config', '--global', '--list')
    const creds = w.podman('exec', container, 'sh', '-c', 'ls -a $HOME; cat $HOME/.git-credentials 2>/dev/null; true')
    expect(!/ghs_|TOKEN|x-access-token/i.test(env + creds) && /url\.http:\/\/127\.0\.0\.1:3129\/git\/github\.com\/\.insteadof=https:\/\/github\.com\//i.test(config),
      'the sandbox holds no repository credential: no token in its environment or files; git goes to github.com through 127.0.0.1:3129/git')
  }

  await r.waitForFunction(() => /idle/.test(document.querySelector('[data-testid=thread-panel] [data-testid=agent-status]')?.textContent ?? ''), null, { timeout: LONG }).catch(() => {})
  await r.evaluate(() => document.querySelectorAll('.thin-scrollbar').forEach(el => { el.scrollTop = el.scrollHeight }))
  await snap(r, 'git-pushed')
  await r.click(`${panel} [data-testid=access-chip]`); await r.waitForSelector(`[data-testid=access-list] [data-access="${org}/${repo}"] [data-testid=access-pushed]`)
  const line = clean(await r.textContent(`[data-testid=access-list] [data-access="${org}/${repo}"]`))
  expect(line.includes(`pushed cowork/${slug} at`) && line.includes('asked by Rosa'), 'the access list: ' + line)
  await snap(r, 'git-access-list')
  await r.keyboard.press('Escape')

  // --- Rosa says it's done; builder resolves the thread, and the access ends ---
  await r.fill(`${panel} [data-testid=composer]`, '@builder thanks, that is all: resolve the thread.')
  await r.keyboard.press('Enter')
  await until('the access to end with the task', () => events('AccessEnded') > 0, LONG)
  await r.waitForSelector(`${panel} [data-testid=access-ended]`)
  ok('builder resolved the thread: AccessEnded, and the thread says so')
  await r.click(`${panel} [data-testid=access-chip]`); await r.waitForSelector(`[data-testid=access-list] [data-access="${org}/${repo}"][data-state=ended]`)
  await snap(r, 'git-access-ended')
  await r.keyboard.press('Escape')
  expect(sql("select count(*) from events where data like '%ghs_%' or data like '%PRIVATE KEY%' or data like '%x-access-token%'")[0][0] === 0, 'no token and no key in any event')

  const phone = await w.browser.newContext({ viewport: { width: 390, height: 844 }, deviceScaleFactor: 2, storageState: await w.R.ctx.storageState() })
  const rp = await phone.newPage()
  await rp.goto(`${w.BASE}/c/${channelId}/t/${thread}`); await rp.waitForSelector('[data-testid=access-chip]')
  await rp.evaluate(() => document.querySelectorAll('.thin-scrollbar').forEach(el => { el.scrollTop = el.scrollHeight }))
  await snap(rp, 'git-phone')
  await phone.close()
  console.log('\ngit on demand: all checks passed')
} catch (e) {
  console.error(e)
  for (const [p, n] of [[a, 'alex'], [r, 'rosa']]) await p.screenshot({ path: `${SHOTS}FAIL-git-${n}.png` }).catch(() => {})
  console.error('--- server log (tail) ---\n' + w.server.log.split('\n').filter(l => /git|access|connection|sandbox|fail|error|exception|warn/i.test(l)).slice(-40).join('\n'))
  if (w.github.log) console.error('--- stand-in git log ---\n' + JSON.stringify(w.github.log.slice(-20)))
  process.exitCode = 1
} finally { clearInterval(allowOthers); await w.cleanup() }
