// Plan's view: a checklist drawn from the canvas's state ({ steps: [{ text, owner?, done }] }) with the canvas SDK. Ticking a step writes a
// JSON Patch against the version on screen; if someone changed the plan since, CoWork refuses it, the SDK hands back the plan as it is now,
// and the tick is made again on that (when it's still the same step). Everyone who sees the thread gets each change at once.
(async () => {
  const root = document.getElementById('plan')
  const CHECK = '<svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="2.4" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M3.5 8.5l3 3 6-7"/></svg>'
  const INFO = '<svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" aria-hidden="true"><circle cx="8" cy="8" r="6.25"/><path d="M8 7.25v4M8 4.75v.01"/></svg>'
  const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c])
  // an owner's colour, from their handle: the same handle is always the same colour
  const colour = h => { let n = 0; for (const ch of h) n = (n * 31 + ch.charCodeAt(0)) >>> 0; return `hsl(${n % 360} 52% 46%)` }

  const canvas = await cowork.connect()
  let state = canvas.state, version = canvas.version, can = canvas.can, note = ''
  const agent = canvas.canvas?.openedBy?.handle

  function draw() {
    const steps = Array.isArray(state?.steps) ? state.steps : []
    const done = steps.filter(s => s.done).length
    root.removeAttribute('aria-busy')
    root.innerHTML = `<h1 data-testid="plan-title">${esc(canvas.canvas?.title ?? canvas.input?.name ?? 'Plan')}</h1>
      <p class="sub" data-testid="plan-progress">${done} of ${steps.length} done · shared with everyone in the thread</p>
      ${steps.length ? `<ol>${steps.map((s, i) => `<li class="step${s.done ? ' done' : ''}${can.write ? '' : ' ro'}" role="checkbox" aria-checked="${!!s.done}"
          aria-disabled="${!can.write}" tabindex="${can.write ? 0 : -1}" data-i="${i}" data-testid="plan-step">
          <span class="box">${s.done ? CHECK : ''}</span><span class="st">${esc(s.text)}</span>
          ${s.owner ? `<span class="who" style="--who:${colour(s.owner)}" title="@${esc(s.owner)}" aria-label="@${esc(s.owner)}">${esc(s.owner[0].toUpperCase())}</span>` : ''}</li>`).join('')}</ol>`
        : '<p class="empty">No steps yet.</p>'}
      ${note ? `<p class="note" role="status">${esc(note)}</p>` : ''}
      ${agent ? `<p class="hint">${INFO}${esc(agent)} sees changes the next time it reads the plan.</p>` : ''}`
  }

  async function tick(i, retried = false) {
    const step = state.steps[i]
    if (!can.write || !step) return
    const patch = [{ op: 'test', path: `/steps/${i}/text`, value: step.text }, { op: 'replace', path: `/steps/${i}/done`, value: !step.done }]
    state = { ...state, steps: state.steps.map((s, j) => j === i ? { ...s, done: !s.done } : s) }
    note = ''; draw()
    try { version = (await canvas.write(patch, { ifVersion: version })).version }
    catch (e) {
      if (e.stale && e.state) {
        state = e.state; version = e.version
        const now = state.steps?.[i]
        if (!retried && now && now.text === step.text && now.done === step.done) return tick(i, true)
        note = 'Someone changed this step just now: here it is as it is.'
      } else note = e.message
      draw()
    }
  }

  root.addEventListener('click', e => { const li = e.target.closest('[data-i]'); if (li) tick(Number(li.dataset.i)) })
  root.addEventListener('keydown', e => {
    const li = e.target.closest('[data-i]')
    if (li && (e.key === ' ' || e.key === 'Enter')) { e.preventDefault(); tick(Number(li.dataset.i)) }
  })
  // a change from anyone, or an older version picked in the canvas (read-only): drawn as it comes, never an older state over a newer one being edited
  canvas.onState((s, v) => { const was = can; can = canvas.can; if (v >= version || !can.write || !was.write) { state = s; version = v; note = ''; draw() } })
  draw()
})()
