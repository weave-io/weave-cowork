// The Forge's view: one pull request, drawn from the canvas's state with the canvas SDK and nothing else. The state comes from forge-service
// (the package's own process, which reads the forge with its own token), so this page never changes it: people see it, agents act on it
// with cowork_canvas_act, and each change the service pushes arrives here as a new version.
(async () => {
  const root = document.getElementById('pr')
  const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c])
  const icon = d => `<svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">${d}</svg>`
  const CHECK = icon('<path d="M3.5 8.5l3 3 6-7"/>'), CROSS = icon('<path d="M4.5 4.5l7 7M11.5 4.5l-7 7"/>'), DOT = icon('<circle cx="8" cy="8" r="2.5"/>')
  const FILE = icon('<path d="M4 1.75h5l3 3v9.5H4z"/><path d="M9 1.75v3h3"/>'), CHEV = icon('<path d="M6 4l4 4-4 4"/>'), INFO = icon('<circle cx="8" cy="8" r="6.25"/><path d="M8 7.25v4M8 4.75v.01"/>')
  const when = iso => { const d = new Date(iso); return isNaN(d) ? '' : d.toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' }) }

  const canvas = await cowork.connect()
  let state = canvas.state ?? {}
  const input = canvas.input ?? {}

  function draw() {
    root.removeAttribute('aria-busy')
    if (!state.title) {
      root.innerHTML = `<p class="waiting" data-testid="pr-waiting">${state.problem ? esc(state.problem) : `Asking forge-service for pull request ${esc(input.number)} on ${esc(input.repo)}…`}</p>`
      return
    }
    const merged = state.status === 'merged'
    const checks = Array.isArray(state.checks) ? state.checks : []
    const comments = Array.isArray(state.comments) ? state.comments : []
    root.innerHTML = `<article class="sheet" data-testid="pr" data-status="${esc(state.status)}">
      <h1>${esc(state.title)} <span class="num">#${esc(state.number)}</span></h1>
      <div class="l2"><span class="pill ${merged ? 'merged' : 'open'}" data-testid="pr-status">${merged ? 'Merged' : state.status === 'closed' ? 'Closed' : 'Open'}</span>
        <span class="mono">${esc(state.head)}</span>${CHEV}<span class="mono">${esc(state.base)}</span><span>· opened by ${esc(state.author)}</span></div>
      <div class="checks">
        ${checks.map(c => `<div><span class="${c.status === 'passed' ? 'ok' : c.status === 'failed' ? 'bad' : 'run'}">${c.status === 'passed' ? CHECK : c.status === 'failed' ? CROSS : DOT}</span>${esc(c.name)}<span class="r">${esc(c.took ?? c.status)}</span></div>`).join('')}
        <div>${FILE}${esc(state.files)} file${state.files === 1 ? '' : 's'} changed<span class="r"><span class="add">+${esc(state.added)}</span> <span class="del">−${esc(state.removed)}</span></span></div>
      </div>
      ${state.body ? `<p class="body">${esc(state.body)}</p>` : ''}
      ${comments.length ? `<section class="comments" aria-label="Comments">${comments.map(c => `<div class="comment" data-testid="pr-comment"><b>${esc(c.by)}</b>${c.at ? `<span class="at">${when(c.at)}</span>` : ''}<p>${esc(c.text)}</p></div>`).join('')}</section>` : ''}
      <div class="acts" data-testid="pr-acts">${INFO}${merged
        ? `Merged by forge-service${state.merged?.by ? ` for ${esc(state.merged.by)}` : ''}${state.merged?.allowedBy ? `, allowed by ${esc(state.merged.allowedBy)}` : ''}${state.merged?.at ? ` at ${when(state.merged.at)}` : ''}`
        : 'Actions: merge (asks whoever answers for the agent), comment'}</div>
    </article>`
  }

  canvas.onState(next => { state = next ?? {}; draw() })
  draw()
})()
