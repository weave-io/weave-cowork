// Notes' view: sticky notes everyone in the thread writes at once. Its state is shared (canvas.json: "state": { "shared": true }): a Yjs
// document this page keeps, bundled with it (a page can't load anything), and CoWork merges and relays everyone's changes through the canvas
// SDK. The notes are a Y.Array of Y.Maps ({ id, text: Y.Text, by }), so two people typing in one note both keep what they typed. Where this
// person is (the note they're in) goes out as presence; everyone else's comes back and rings their note in their colour, with their name.
// Build: bun install && bun run build (writes notes.js, which index.html loads).
import * as Y from 'yjs'

const root = document.getElementById('notes')
const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c])
const PLUS = '<svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" aria-hidden="true"><path d="M8 3.5v9M3.5 8h9"/></svg>'
const X = '<svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" aria-hidden="true"><path d="M4.5 4.5l7 7M11.5 4.5l-7 7"/></svg>'

// a classic script, not a module (a module's file doesn't load in the sandboxed frame): everything waits for connect() here
;(async () => {
const canvas = await cowork.connect()
const shared = canvas.shared
const doc = new Y.Doc()
const notes = doc.getArray('notes')
const FROM_COWORK = 'cowork'
if (shared) {
  Y.applyUpdate(doc, shared.state, FROM_COWORK)
  shared.onUpdate(u => Y.applyUpdate(doc, u, FROM_COWORK))
  doc.on('update', (u, origin) => { if (origin !== FROM_COWORK) shared.update(u) })
}
const can = () => !!shared && canvas.can?.write
let people = []
canvas.onPresence(list => { people = list; marks() })

/** The note this person is in, said to everyone: `{ note: id }`, or nothing. */
let here = null
function say(id) { if (id === here) return; here = id; canvas.where(id ? { note: id } : null) }

function add() {
  const n = new Y.Map()
  const id = `n${Date.now().toString(36)}${Math.random().toString(36).slice(2, 6)}`
  doc.transact(() => { n.set('id', id); n.set('text', new Y.Text()); n.set('by', canvas.me?.handle ?? ''); notes.push([n]) })
  requestAnimationFrame(() => root.querySelector(`[data-note="${id}"] textarea`)?.focus())
}
function remove(id) {
  const i = notes.toArray().findIndex(n => n.get('id') === id)
  if (i >= 0) notes.delete(i, 1)
}

/** A textarea's change as the smallest edit to its Y.Text (what's the same at the start and the end stays), so others' typing merges with it. */
function edit(text, now) {
  const was = text.toString()
  let p = 0
  while (p < was.length && p < now.length && was[p] === now[p]) p++
  let s = 0
  while (s < was.length - p && s < now.length - p && was[was.length - 1 - s] === now[now.length - 1 - s]) s++
  doc.transact(() => {
    if (was.length - p - s > 0) text.delete(p, was.length - p - s)
    if (now.length - p - s > 0) text.insert(p, now.slice(p, now.length - s))
  })
}

function draw() {
  const list = notes.toArray()
  const focused = document.activeElement?.closest?.('[data-note]')?.dataset.note
  const caret = document.activeElement instanceof HTMLTextAreaElement ? [document.activeElement.selectionStart, document.activeElement.selectionEnd] : null
  root.removeAttribute('aria-busy')
  root.innerHTML = `
    <header><h1>${esc(canvas.canvas?.title ?? 'Notes')}</h1>
      ${can() ? `<button class="add" data-testid="notes-add">${PLUS}Add a note</button>` : ''}</header>
    ${list.length ? '' : `<p class="empty" data-testid="notes-empty">No notes yet.${can() ? ' Add one, and everyone in the thread sees it as you type.' : ''}</p>`}
    <div class="wall">${list.map(n => `
      <div class="note" data-testid="note" data-note="${esc(n.get('id'))}">
        <textarea data-testid="note-text" aria-label="Note" placeholder="Write here…" ${can() ? '' : 'readonly'}>${esc(n.get('text')?.toString())}</textarea>
        <div class="f"><span class="by">${esc(n.get('by'))}</span><span class="here" data-testid="note-here"></span>
          ${can() ? `<button class="rm" aria-label="Remove this note" data-testid="note-remove">${X}</button>` : ''}</div>
      </div>`).join('')}</div>`
  for (const el of root.querySelectorAll('[data-note]')) {
    const id = el.dataset.note, n = list.find(x => x.get('id') === id)
    const area = el.querySelector('textarea')
    area.addEventListener('input', () => edit(n.get('text'), area.value))
    area.addEventListener('focus', () => say(id))
    area.addEventListener('blur', () => setTimeout(() => { if (!root.contains(document.activeElement)) say(null) }, 0))
    el.querySelector('.rm')?.addEventListener('click', () => remove(id))
  }
  root.querySelector('.add')?.addEventListener('click', add)
  if (focused) {
    const area = root.querySelector(`[data-note="${focused}"] textarea`)
    if (area) { area.focus(); if (caret) area.setSelectionRange(Math.min(caret[0], area.value.length), Math.min(caret[1], area.value.length)) }
  }
  marks()
}

/** Everyone else's note ringed in their colour, with their names under it. */
function marks() {
  for (const el of root.querySelectorAll('[data-note]')) {
    const in_ = people.filter(p => p.position?.note === el.dataset.note)
    el.style.setProperty('--c', in_[0]?.colour ?? 'transparent')
    el.classList.toggle('with', in_.length > 0)
    el.querySelector('.here').innerHTML = in_.map(p => `<span class="who" style="--c:${esc(p.colour)}">${esc(p.agent ? p.handle : p.name.split(' ')[0])}</span>`).join('')
  }
}

// a change from anyone draws again; the note being typed in keeps its caret (only its text is set, if someone else changed it)
notes.observeDeep(events => {
  const onlyText = events.every(e => e.target instanceof Y.Text)
  const active = document.activeElement
  if (onlyText) {
    for (const e of events) {
      const id = e.target.parent?.get?.('id')
      const area = root.querySelector(`[data-note="${id}"] textarea`)
      if (!area || area.value === e.target.toString()) continue
      const keep = area === active ? [area.selectionStart, area.selectionEnd, area.value] : null
      area.value = e.target.toString()
      if (keep) {
        // shift this person's caret by what changed before it
        const delta = area.value.length - keep[2].length
        const at = keep[0] > 0 && area.value.slice(0, keep[0]) !== keep[2].slice(0, keep[0]) ? Math.max(0, keep[0] + delta) : keep[0]
        area.setSelectionRange(at, Math.max(at, keep[1] + (at - keep[0])))
      }
    }
    return
  }
  draw()
})
draw()
})()
