// Board's view: cards in columns, drawn from the canvas's state ({ columns: [{ id, name }], cards: [{ id, text, column, owner? }] }) with the
// canvas SDK and nothing else. Clicking a card moves it to the next column (from the last, back to the first): a JSON Patch against the
// version on screen, which first tests that the card at that place is still the same card. If someone changed the board since, CoWork
// refuses it, the SDK hands back the board as it is now, and the move is made again there. Everyone who sees the thread gets each change at once.
(async () => {
  const root = document.getElementById('board')
  const CHEV = '<svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M6 4l4 4-4 4"/></svg>'
  const INFO = '<svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" aria-hidden="true"><circle cx="8" cy="8" r="6.25"/><path d="M8 7.25v4M8 4.75v.01"/></svg>'
  const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c])
  // an owner's colour, from their handle: the same handle is always the same colour
  const colour = h => { let n = 0; for (const ch of h) n = (n * 31 + ch.charCodeAt(0)) >>> 0; return `hsl(${n % 360} 52% 46%)` }

  const canvas = await cowork.connect()
  let state = canvas.state, version = canvas.version, can = canvas.can, note = '', moved = null
  const agent = canvas.canvas?.openedBy?.handle

  const columns = () => Array.isArray(state?.columns) ? state.columns : []
  const cards = () => Array.isArray(state?.cards) ? state.cards : []
  const next = col => { const cs = columns(), i = cs.findIndex(c => c.id === col); return cs[(i + 1) % cs.length] }

  function draw() {
    root.removeAttribute('aria-busy')
    const cs = columns()
    root.innerHTML = `<div class="cols" style="--n:${cs.length}">${cs.map(c => {
      const mine = cards().map((k, i) => ({ k, i })).filter(x => x.k.column === c.id)
      return `<section class="col" data-column="${esc(c.id)}" data-testid="board-column" aria-label="${esc(c.name)}">
        <h2><span>${esc(c.name)}</span><span class="n" data-testid="board-count">${mine.length}</span></h2>
        ${mine.map(({ k, i }) => {
          const to = next(c.id)
          return `<button class="card${moved === k.id ? ' moved' : ''}" data-i="${i}" data-card="${esc(k.id)}" data-testid="board-card" ${can.write ? '' : 'disabled'}
            title="${can.write ? `Move to ${esc(to?.name)}` : ''}"><span class="t">${esc(k.text)}</span>
            <span class="f">${can.write ? `<span class="mv">${cs.indexOf(to) === 0 ? `back to ${esc(to?.name)}` : 'move on'} ${CHEV}</span>` : '<span></span>'}
            ${k.owner ? `<span class="who" style="--who:${colour(k.owner)}" title="@${esc(k.owner)}" aria-label="@${esc(k.owner)}">${esc(k.owner[0].toUpperCase())}</span>` : ''}</span></button>`
        }).join('')}</section>`
    }).join('')}</div>
      ${note ? `<p class="note" role="status">${esc(note)}</p>` : ''}
      <p class="hint">${INFO}${can.write ? 'Click a card to move it. Everyone in the thread sees the same board.' : 'This version is read-only.'}${agent ? ` ${esc(agent)} sees moves the next time it reads the board.` : ''}</p>`
  }

  async function move(i, retried = false) {
    const card = cards()[i]
    if (!can.write || !card) return
    const to = next(card.column)
    if (!to) return
    const patch = [{ op: 'test', path: `/cards/${i}/id`, value: card.id }, { op: 'replace', path: `/cards/${i}/column`, value: to.id }]
    state = { ...state, cards: cards().map((k, j) => j === i ? { ...k, column: to.id } : k) }
    moved = card.id; note = ''; draw()
    try { version = (await canvas.write(patch, { ifVersion: version })).version }
    catch (e) {
      if (e.stale && e.state) {
        state = e.state; version = e.version
        const at = cards().findIndex(k => k.id === card.id)
        if (!retried && at >= 0 && cards()[at].column === card.column) return move(at, true)
        note = 'Someone moved this card just now: here is the board as it is.'
      } else note = e.message
      draw()
    }
  }

  root.addEventListener('click', e => { const b = e.target.closest('[data-i]'); if (b) move(Number(b.dataset.i)) })
  // a change from anyone, or an older version picked in the canvas (read-only): drawn as it comes, never an older state over a newer one being edited
  canvas.onState((s, v) => { const was = can; can = canvas.can; if (v >= version || !can.write || !was.write) { state = s; version = v; note = ''; moved = null; draw() } })
  draw()
})()
