// Live check: Preview's actions (read, click, screenshot) with a REAL model, for both kinds of agent. A scratch server, Alex (an admin, the lead
// of Checkout app), Rosa and Sam in three browsers, OpenCode 2.4.1 with this machine's GitHub Copilot sign-in (the user agreed, 25 Nov 2026), and
// Checkout app with a repository (a scratch checkout-app with a shop page and its small dev server, serve.pl).
// The demo, once per agent: Rosa asks it in #checkout-app to start the shop's dev server in its workspace, open Preview, then read the page,
// click Pay and take a screenshot with cowork_canvas_act, and tell her the order code, which the page only draws in a picture (a <canvas>, so
// it's in no text the page has) → it does, Preview opens beside Rosa's thread and Sam opens it too, both see its tool rows → its answer has the
// code: the screenshot reached the model as an image; and no event holds the picture, only a line about it.
//   1. researcher, Alex's personal agent, on a real runner on this machine, whose Preview actions drive this machine's Chrome or Chromium
//      (COWORK_CHROMIUM, default Playwright's);
//   2. builder, a team agent on the -browser sandbox image, in a sandbox on a real pool (rootless podman, under gVisor), its model through the
//      server's gateway;
//   3. reviewer, a team agent on the plain image: its screenshot fails with the message that names the -browser image.
// What the model writes varies, so the check looks at the events, the canvas and the code, and prints the agents' answers for a person to read.
//   PLAYWRIGHT_HOST_PLATFORM_OVERRIDE=ubuntu24.04-x64 PORT=5882 node tests/live/canvas-preview-act.mjs
//   (build web/, the server and the runner first, and the two images with this checkout's runner:
//    TAG=cowork-sandbox-opencode:2.4.1-live deploy/sandbox/build.sh; TAG=cowork-sandbox-opencode:2.4.1-live-browser deploy/sandbox/build.sh --browser;
//    COWORK_SANDBOX_IMAGE and COWORK_BROWSER_IMAGE pick others. SHOTS_DIR for the screenshots, default ~/.cache/cowork-tmp/canvas-preview-act-shots/)
import { homedir } from 'node:os'
import { mkdirSync, symlinkSync, existsSync, writeFileSync, rmSync, createWriteStream } from 'node:fs'
import { execFileSync, spawn } from 'node:child_process'
import net from 'node:net'
import { launch, person, expect, ok, setUp, ssoJoin, MODEL, chromiumPath } from './lib.mjs'
import { scratch, REPO, toFullView } from '../e2e/scratch.mjs'

process.env.COWORK_CHROMIUM ??= chromiumPath()        // researcher's runner drives this machine's Chromium (Playwright's, where no Chrome is on PATH)
const cw = scratch('canvas-preview-act', 5882)
const { BASE } = cw
const SHOTS = (process.env.SHOTS_DIR ?? `${homedir()}/.cache/cowork-tmp/canvas-preview-act-shots/`).replace(/\/?$/, '/')
mkdirSync(SHOTS, { recursive: true })
const HARNESS = `${homedir()}/.weave/harnesses/opencode2/.opencode/bin/opencode acp`
const SIGN_IN = `${homedir()}/.local/share/opencode/auth.json`
const BROWSER_IMAGE = process.env.COWORK_BROWSER_IMAGE || 'cowork-sandbox-opencode:2.4.1-live-browser'
const PLAIN_IMAGE = process.env.COWORK_SANDBOX_IMAGE || 'cowork-sandbox-opencode:2.4.1-live'
const RUNNER = `${REPO}/src/CoWork.Runner/bin/${process.env.COWORK_CONFIGURATION ?? 'Debug'}/net10.0/cowork-runner.dll`
const clean = (t) => (t ?? '').replace(/\s+/g, ' ').trim()
const podman = (...a) => execFileSync('podman', a, { stdio: ['ignore', 'pipe', 'pipe'] }).toString().trim()
for (const image of [BROWSER_IMAGE, PLAIN_IMAGE]) try { podman('image', 'exists', image) } catch { throw new Error(`FAILED: no image ${image}; build it first (see the top of this file)`) }

// OpenCode's own config and sign-in in researcher's runner's scratch XDG folders (scratch.mjs): edits and the shell allowed (it starts a dev
// server in its worktree), no web; the model from lib.mjs
mkdirSync(`${cw.DIR}/config/opencode`, { recursive: true })
writeFileSync(`${cw.DIR}/config/opencode/opencode.json`, JSON.stringify({ $schema: 'https://opencode.ai/config.json', permission: { edit: 'allow', bash: 'allow', webfetch: 'deny' }, ...MODEL }))
if (MODEL.model?.startsWith('github-copilot/') && existsSync(SIGN_IN)) { mkdirSync(`${cw.DIR}/xdg-data/opencode`, { recursive: true }); symlinkSync(SIGN_IN, `${cw.DIR}/xdg-data/opencode/auth.json`) }

// an invented checkout-app with a shop page and its dev server. The order code is drawn on a <canvas> from numbers, so it's in no text the page
// has: only a picture of the page shows it. perl, because it's in the sandbox image (Debian's perl-base) and on this machine; python3 isn't in the image.
const CODE = `LMN-${1000 + Math.floor(Math.random() * 9000)}`
const SEED = `${cw.DIR}/seed`, BARE = `${cw.DIR}/checkout-app.git`
const git = (cwd, ...args) => execFileSync('git', ['-c', 'user.name=Alex', '-c', 'user.email=alex@lumen.example', ...args], { cwd }).toString()
const page = (title, body) => `<!doctype html><html lang="en"><head><meta charset="utf-8"><title>${title}</title><style>
body { font: 16px/1.5 system-ui, sans-serif; margin: 40px auto; max-width: 640px; color: #1d2433 }
.item, .total { display: flex; justify-content: space-between; border-bottom: 1px solid #dde2ea; padding: 10px 0 } .total { font-weight: 700 }
.pay { display: inline-block; margin: 20px 0; padding: 10px 22px; border-radius: 8px; background: #2f6f4f; color: #fff; text-decoration: none; font-weight: 600 }
canvas { display: block; margin-top: 12px; border: 1px dashed #b8c0cc; border-radius: 8px }
</style></head><body>${body}</body></html>\n`
for (const [path, text] of Object.entries({
  'README.md': '# checkout-app\n\nThe Lumen shop\'s checkout. Run its dev server with `perl serve.pl <port> shop`.\n',
  'serve.pl': `#!/usr/bin/perl
# The shop's dev server: serves a folder on localhost. perl serve.pl <port> <folder>
use strict; use warnings; use IO::Socket::INET;
my ($port, $root) = (shift // 4173, shift // 'shop');
my $server = IO::Socket::INET->new(LocalAddr => '127.0.0.1', LocalPort => $port, Listen => 16, ReuseAddr => 1) or die "can't listen on $port: $!\\n";
my %types = (html => 'text/html; charset=utf-8', css => 'text/css', js => 'text/javascript', png => 'image/png');
$SIG{CHLD} = 'IGNORE';
print "serving $root on http://localhost:$port\\n";
while (my $c = $server->accept) {
  if (fork) { close $c; next }
  my $line = <$c> // exit;
  while (my $h = <$c>) { last if $h =~ /^\\r?\\n$/ }
  my ($path) = $line =~ m{^(?:GET|HEAD) (/[^ ?#]*)}; $path //= '/'; $path .= 'index.html' if $path =~ m{/$};
  my $file = "$root$path";
  if ($path !~ /\\.\\./ && -f $file && open my $fh, '<:raw', $file) {
    local $/; my $body = <$fh>; my ($ext) = $file =~ /\\.(\\w+)$/;
    print $c "HTTP/1.1 200 OK\\r\\nContent-Type: " . ($types{$ext // ''} // 'application/octet-stream') . "\\r\\nContent-Length: " . length($body) . "\\r\\nConnection: close\\r\\n\\r\\n$body";
  } else { print $c "HTTP/1.1 404 Not Found\\r\\nContent-Type: text/plain\\r\\nContent-Length: 10\\r\\nConnection: close\\r\\n\\r\\nnot found\\n" }
  close $c; exit;
}
`,
  'shop/index.html': page('Lumen shop', `<h1>Lumen shop</h1><p>Your basket</p>
<div class="item"><span>Desk lamp</span><span>$48.00</span></div><div class="total"><span>Total</span><span>$48.00</span></div>
<a class="pay" href="paid.html">Pay $48.00</a>
<p>Your order code is on the ticket:</p><canvas id="ticket" width="360" height="110"></canvas>
<script>
const t = document.getElementById('ticket').getContext('2d')
t.fillStyle = '#1d2433'; t.font = 'bold 56px monospace'; t.textBaseline = 'middle'
t.fillText([${[...CODE].map(ch => ch.charCodeAt(0) + 7).join(', ')}].map(n => String.fromCharCode(n - 7)).join(''), 24, 56)
</script>`),
  'shop/paid.html': page('Paid · Lumen shop', '<h1>Paid</h1><p>Thank you: your desk lamp is on its way.</p><a href="index.html">Back to the shop</a>'),
})) { mkdirSync(`${SEED}/${path.split('/').slice(0, -1).join('/') || '.'}`, { recursive: true }); writeFileSync(`${SEED}/${path}`, text) }
git(SEED, 'init', '-q', '-b', 'main'); git(SEED, 'add', '.'); git(SEED, 'commit', '-q', '-m', 'The shop and its dev server'); git(cw.DIR, 'clone', '-q', '--bare', SEED, BARE)

const browser = await launch()
const A = await person(browser), R = await person(browser), S = await person(browser)
const a = A.page, r = R.page, s = S.page
const threadView = '[data-testid=thread-view]'
const sql = (q) => cw.sql(q)
const api = (p, method, path, body) => p.evaluate(async ([method, path, body]) => {
  const res = await fetch('/api' + path, { method, headers: body ? { 'Content-Type': 'application/json' } : undefined, body: body ? JSON.stringify(body) : undefined })
  return { status: res.status, body: await res.json().catch(() => null) }
}, [method, path, body])
const until = async (what, probe, ms = 420000) => { const end = Date.now() + ms; for (;;) { const v = await probe(); if (v) return v; if (Date.now() > end) throw new Error('FAILED: timed out waiting for ' + what); await new Promise(res => setTimeout(res, 500)) } }
const freePort = () => new Promise(res => { const srv = net.createServer().listen(0, '127.0.0.1', () => { const p = srv.address().port; srv.close(() => res(p)) }) })
const stopGroup = (p) => new Promise(res => { if (!p || p.exitCode !== null) return res(); p.once('exit', res); try { process.kill(-p.pid, 'SIGTERM') } catch { return res() } setTimeout(res, 8000) })
const shot = async (p, name) => {
  await p.waitForFunction(() => document.getAnimations().every(x => x.playState !== 'running' || x.effect?.getTiming().iterations === Infinity))
  await p.screenshot({ path: `${SHOTS}${name}.png` })
}
async function inTheme(p, theme) {
  await p.evaluate(t => localStorage.setItem('weave:theme', t), theme)
  await p.reload(); await p.waitForSelector(threadView)
}
/** Whoever answers for an agent allows what its harness asks (a shell command, an edit), as a person following the thread would. */
let allowed = 0
async function allowAsks() {
  for (const p of [a, r]) for (const b of await p.$$('[data-testid=ask-card] button[data-answer]')) {
    const id = await b.getAttribute('data-answer')
    if (/reject|deny/i.test(id)) continue
    await b.click().catch(() => {}); allowed++; break
  }
}

let pool = null, poolKey = null, devPort = null, passed = false
// the pool's data in a short folder of its own: its sandboxes' sockets live there, and a Unix socket's path has at most 108 characters
const POOL_DIR = `${homedir()}/.cache/cw-pa-${new URL(BASE).port}`
function startPool(args) {
  rmSync(POOL_DIR, { recursive: true, force: true })
  const log = createWriteStream(`${cw.DIR}/pool.log`)
  const p = spawn('dotnet', [RUNNER, ...args], { env: { ...process.env, COWORK_RUNNER_CONFIG: `${POOL_DIR}/config`, COWORK_RUNNER_DATA: `${POOL_DIR}/data` }, stdio: ['ignore', 'pipe', 'pipe'], detached: true })
  p.log = ''
  for (const st of [p.stdout, p.stderr]) st.on('data', d => { p.log += d; log.write(d) })
  return p
}

/** Rosa asks `agent` to try the shop through Preview's actions, in a new thread in #checkout-app; Sam opens the thread. Returns the thread. */
async function rosaAsks(agent, port) {
  await r.goto(`${BASE}`); await r.click('[data-channel=checkout-app]')
  await r.fill('[data-testid=composer]', `@${agent} Try our shop as a customer would. In your workspace, start its dev server in the background with exactly this command: ` +
    `nohup perl serve.pl ${port} shop > /dev/null 2>&1 & and once it answers, open it in a Preview canvas beside this thread with CoWork's canvas tools. ` +
    'Then use Preview\'s actions with cowork_canvas_act: read the page, click the Pay button, and take a screenshot of the shop\'s first page. ' +
    'Tell me what the page says, what happened when you clicked Pay, and the order code on the ticket: it\'s only in the picture, so read it from your screenshot.')
  await r.keyboard.press('Enter')
  await toFullView(r)
  const [thread, channel] = await until('the thread', () => sql('select root_id, channel_id from threads order by root_id desc limit 1')[0], 30000)
  await s.goto(`${BASE}/c/${channel}/threads/${thread}`); await s.waitForSelector(threadView)
  return { thread, channel }
}
const turnsOver = (thread) => sql(`select count(*) from events where stream_id='thread-${thread}' and type in ('TurnEnded','TurnFailed','TurnInterrupted')`)[0][0]
const acted = (since) => sql(`select type, json_extract(data,'$.action'), json_extract(data,'$.text'), length(data) from events where type in ('CanvasActed','CanvasActionFailed') and json_extract(data,'$.kind')='preview' and position > ${since} order by position`)
const lastPosition = () => sql('select coalesce(max(position), 0) from events')[0][0]
async function answerIn(p) { return clean(await p.locator(`${threadView} [data-post]`).last().textContent()) }
/** The thread's tool rows as `p` sees them, every run opened. */
async function toolRows(p) {
  for (const b of await p.$$(`${threadView} [data-testid=tool-run-summary][aria-expanded=false]`)) await b.click()
  return (await p.$$eval(`${threadView} [data-testid=tool-row]`, rows => rows.map(x => x.textContent.replace(/\s+/g, ' ').trim())))
}
/** Opens the thread's Preview for `p` (its card, unless it's open already) and waits for the shop in its frame. */
async function previewOf(p, canvas) {
  if (!(await p.$(`[data-testid=canvas][data-canvas="${canvas}"] [data-testid=preview-frame]`)))
    await p.locator(`${threadView} [data-testid=canvas-card][data-canvas="${canvas}"] [data-testid=canvas-card-open]`).last().click()
  const f = await (await p.waitForSelector(`[data-testid=canvas][data-canvas="${canvas}"] [data-testid=preview-frame]`, { timeout: 60000 })).contentFrame()
  await f.waitForFunction(() => document.title.includes('Lumen shop'), null, { timeout: 60000 })
  return f.title()
}

/** One agent, one run of the demo: the canvas, the actions, the tool rows, the code, nothing stored but lines; screenshots as `name`. */
async function tryTheShop(agent, agentId, port, name, where) {
  const since = lastPosition()
  const { thread } = await rosaAsks(agent, port)
  await until(`${agent}'s turn to end`, async () => { await allowAsks(); return turnsOver(thread) >= 1 })
  const pv = sql(`select data from events where type='CanvasOpened' and position > ${since}`).map(([d]) => JSON.parse(d)).find(d => d.kind === 'preview')
  expect(pv && pv.input.port === port && pv.input.agent === agentId, `${agent} (${where}) started the dev server and opened Preview: ${pv ? `canvas-${pv.canvasId} "${pv.title}", port ${pv.input.port}` : 'nothing'}`)
  const done = acted(since)
  ok(`${agent}'s Preview actions: ${done.map(([type, action, text]) => `${action}${type === 'CanvasActionFailed' ? ' (failed)' : ''}: "${text}"`).join(' | ') || 'none'}`)
  const ran = new Set(done.filter(([type]) => type === 'CanvasActed').map(([, action]) => action))
  expect(ran.has('read') && ran.has('click') && ran.has('screenshot'), `it read the page, clicked and took a screenshot, in a headless browser beside its dev server`)
  const answer = await answerIn(r)
  ok(`${agent} said: "${answer}"`)
  expect(answer.includes(CODE), `its answer has the order code ${CODE}, which only the screenshot shows: the picture reached the model as an image`)
  const stored = sql(`select count(*), coalesce(max(length(data)), 0) from events where position > ${since} and (data like '%iVBORw0KGgo%' or data like '%"png"%')`)[0]
  const shotLine = done.find(([type, action]) => type === 'CanvasActed' && action === 'screenshot')
  expect(stored[0] === 0 && shotLine[3] < 2000, `no event holds the picture: the screenshot is recorded as a line (${shotLine[3]} bytes of event data): "${shotLine[2]}"`)
  for (const [p, who] of [[r, 'Rosa'], [s, 'Sam']]) {
    const title = await previewOf(p, pv.canvasId)
    const rows = await toolRows(p)
    // calls made side by side share a row ("cowork_canvas_act read, cowork_canvas_act screenshot"): count the calls, not the rows
    const acts = rows.join(' ').match(/canvas_act/g)?.length ?? 0
    expect(acts >= 3, `${who} sees the shop in Preview beside the thread ("${title}") and ${agent}'s tool rows, with ${acts} cowork_canvas_act calls: ${rows.join(' · ')}`)
    // the code is in the page's script too (a model without a browser decodes it from there): this one never opened the page's files
    if (who === 'Rosa') expect(rows.every(t => !/shop\/|index\.html/.test(t)), `${agent} never read the shop's files, so the code came from the picture`)
  }
  for (const theme of ['dark', 'light']) for (const [p, who] of [[r, 'rosa'], [s, 'sam']]) {
    await inTheme(p, theme); await previewOf(p, pv.canvasId); await toolRows(p)
    await p.locator(`${threadView} [data-post]`).last().scrollIntoViewIfNeeded()
    await shot(p, `${name}-${who}-${theme}`)
  }
  return { thread, answer, done }
}

try {
  await cw.startServer()
  await a.goto(BASE)
  await setUp(a, 'alex', 'Alex')
  for (const [p, handle, name] of [[r, 'rosa', 'Rosa'], [s, 'sam', 'Sam']]) {
    const { body: { code } } = await api(a, 'POST', '/invites', {})
    await p.goto(`${BASE}/invite/${code}`); await ssoJoin(p, handle, name); await p.waitForSelector('[data-channel=general]')
  }
  const id = (h) => sql(`select id from members where handle='${h}'`)[0][0]
  const { status, body: { id: project } } = await api(a, 'POST', '/projects', { name: 'Checkout app', about: 'Cart, payment and order confirmation', memberIds: [id('rosa'), id('sam')],
    folder: { kind: 'repository', name: 'checkout-app', url: BARE, branch: 'main' }, channels: [{ name: 'checkout-app', kind: 'text' }] })
  expect(status === 200, 'Alex set up Lumen Labs; Rosa and Sam joined; Checkout app has its repository, checkout-app on main (a shop page and its dev server)')

  // --- researcher, Alex's personal agent, on a real runner with OpenCode ---
  await a.click('[data-testid=server-menu]'); await a.click('[data-testid=menu-invite-agent]')
  await a.fill('[name=handle]', 'researcher'); await a.fill('[name=about]', 'Works on the checkout app')
  await a.fill('[name=instructions]', 'You are researcher, on the Lumen Labs checkout app. Keep answers short. Use CoWork\'s tools when people ask for something beside the thread.')
  await a.fill('[name=harness]', HARNESS); await a.fill('[name=agentFolder]', `${cw.DIR}/agent`)
  await a.click('button:has-text("Create agent")')
  await a.waitForSelector('[data-testid=runner-command]')
  cw.startRunner(clean(await a.textContent('[data-testid=runner-command]')).split(' ').at(-1), { host: 'alex-laptop' })
  await a.waitForSelector('[data-testid=agent-connected]', { timeout: 30000 })
  await a.keyboard.press('Escape')
  expect((await api(a, 'PUT', `/projects/${project}/agents/${id('researcher')}`, { takesWorkFrom: 'members' })).status === 200,
    `researcher runs on alex-laptop with ${HARNESS.split('/').at(-1)}${MODEL.model ? `, model ${MODEL.model}` : ''}; its Preview actions use ${process.env.COWORK_CHROMIUM}`)

  // --- a pool under gVisor, the models through the gateway, and two team agents: builder on the -browser image, reviewer on the plain one ---
  const { body: { command } } = await api(a, 'POST', '/pools', {})
  pool = startPool([...command.split(' ').slice(1), '--host', 'build-02'])
  await until('the pool to connect', () => /labels cowork\.pool=(\S+);/.test(pool.log), 60000)
  poolKey = /labels cowork\.pool=(\S+);/.exec(pool.log)[1]
  expect((await api(a, 'PUT', '/settings/models', { kind: 'github-copilot' })).status === 200, `pool-01 connected (${/under gVisor/.test(pool.log) ? 'under gVisor' : 'not under gVisor'}); models from GitHub Copilot through the gateway`)
  const team = {}
  for (const [handle, image] of [['builder', BROWSER_IMAGE], ['reviewer', PLAIN_IMAGE]]) {
    const { status: made, body } = await api(a, 'POST', '/agents', { handle, about: 'Tries the checkout app', instructions: `You are ${handle}, on the Lumen Labs checkout app. Keep answers short. Use CoWork's tools when people ask for something beside the thread.`,
      harnessCommand: 'opencode acp', placement: 'pool', image, model: 'claude-haiku-4.5' })
    if (made !== 200) throw new Error(`FAILED: making ${handle}: ${made} ${JSON.stringify(body)}`)
    team[handle] = body.agentId
    await api(a, 'PUT', `/projects/${project}/agents/${body.agentId}`, { takesWorkFrom: 'members' })
  }
  ok(`builder (a team agent on ${BROWSER_IMAGE}) and reviewer (on ${PLAIN_IMAGE}) in Checkout app`)

  // --- 1. the personal agent ---
  devPort = await freePort()
  const personal = await tryTheShop('researcher', id('researcher'), devPort, 'preview-act-live-personal', 'a personal agent on alex-laptop')

  // --- 2. the team agent on the -browser image, in a sandbox ---
  const sandboxed = await tryTheShop('builder', team.builder, 4173, 'preview-act-live-team', 'a team agent in a sandbox on pool-01')
  expect(/under gVisor/.test(pool.log) && pool.log.includes(BROWSER_IMAGE), `builder's sandbox ran ${BROWSER_IMAGE} under gVisor, with no network`)

  // --- 3. the team agent on the plain image: its screenshot names the -browser image ---
  const since = lastPosition()
  const { thread } = await rosaAsks('reviewer', 4173)
  await until('reviewer\'s turn to end', async () => { await allowAsks(); return turnsOver(thread) >= 1 })
  const failed = acted(since).filter(([type]) => type === 'CanvasActionFailed')
  const tool = sql(`select json_extract(data,'$.detail') from events where type='CoworkToolCalled' and json_extract(data,'$.tool')='cowork_canvas_act' and position > ${since}`)
  ok(`reviewer's Preview actions: ${acted(since).map(([type, action, text]) => `${action}${type === 'CanvasActionFailed' ? ' (failed)' : ''}: "${text}"`).join(' | ') || 'none'}`)
  const said = await answerIn(r)
  ok(`reviewer said: "${said}"`)
  expect(failed.length >= 1 && failed.every(([, , text]) => /-browser image/.test(text)), `on the plain image its actions fail with the message naming the -browser image: "${failed[0]?.[2]}"`)
  for (const theme of ['dark', 'light']) { await inTheme(r, theme); await r.locator(`${threadView} [data-post]`).last().scrollIntoViewIfNeeded(); await toolRows(r); await shot(r, `preview-act-live-plain-image-rosa-${theme}`) }

  const sizes = podman('images', '--format', '{{.Repository}}:{{.Tag}} {{.Size}}').split('\n').filter(l => l.includes(BROWSER_IMAGE) || l.includes(PLAIN_IMAGE))
  ok(`the images: ${sizes.join('; ')}; whoever answered allowed ${allowed} harness ask(s)`)
  ok(`researcher: "${personal.answer}" · builder: "${sandboxed.answer}"`)
  passed = true
  console.log('CANVAS PREVIEW ACT LIVE CHECK PASSED')
} catch (e) {
  console.log(String(e.stack ?? e).split('\n').slice(0, 6).join('\n'))
  console.log('--- server log (tail) ---\n' + cw.tail(cw.server)); console.log('--- runner log (tail) ---\n' + cw.tail(cw.runner, 40)); console.log('--- pool log (tail) ---\n' + cw.tail(pool, 40))
  try { await r.screenshot({ path: `${SHOTS}failed-rosa.png` }) } catch { }
  process.exitCode = 1
} finally {
  await browser.close().catch(() => {})
  await stopGroup(pool)
  await cw.stop()
  if (poolKey) {
    for (const c of podman('ps', '-aq', '--filter', `label=cowork.pool=${poolKey}`).split('\n').filter(Boolean)) podman('rm', '-f', c)
    for (const v of podman('volume', 'ls', '-q', '--filter', `label=cowork.pool=${poolKey}`).split('\n').filter(Boolean)) podman('volume', 'rm', v)
    console.log(`removed every container and volume labelled cowork.pool=${poolKey}`)
  }
  rmSync(POOL_DIR, { recursive: true, force: true })
  // researcher's dev server outlives the harness (nohup): stop it by its port, never by name
  if (devPort) try { const pid = /pid=(\d+)/.exec(execFileSync('ss', ['-ltnpH', `sport = :${devPort}`]).toString())?.[1]; if (pid) process.kill(Number(pid), 'SIGTERM') } catch { }
  if (!passed) process.exitCode = 1
}
