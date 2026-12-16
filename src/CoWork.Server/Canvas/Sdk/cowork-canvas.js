// The canvas SDK (CoWork, pluggable canvas): what every frame kind's page gets, inline at the top of its <head>, before its own scripts.
// The page runs in a sandboxed frame on the artifact origin with connect-src 'none', so it reaches nothing but the canvas host beside it:
// it posts messages to its parent, and only its parent's answers are read. The host acts with the person's own sign-in and checks every
// message (that it comes from this frame, what it asks for); CoWork checks every change against the kind's state schema.
//
//   const canvas = await cowork.connect()     // { input, state, version, me, theme, can, canvas, artifact }
//   canvas.onState((state, version, by) => draw(state))
//   await canvas.write(patch, { ifVersion })  // a JSON Patch; rejects with { stale: true, version, state } if someone changed it since
//   canvas.reply('Move "Tax rounding" to done?')   // into the ask box under the canvas; the person sends it
//   canvas.attention('2 steps need you')      // a dot on the canvas's tab; attention(null) clears it
//
// A kind that declares its state shared ("state": { "shared": true }) keeps it as a Yjs document, which the page bundles itself (it can't load
// anything): everyone's changes merge as they type. Then connect() also gives `shared`:
//   Y.applyUpdate(doc, canvas.shared.state, 'cowork')           // the whole state now (a Yjs update, a Uint8Array)
//   canvas.shared.onUpdate(u => Y.applyUpdate(doc, u, 'cowork'))  // everyone else's changes, as they're made
//   doc.on('update', (u, origin) => { if (origin !== 'cowork') canvas.shared.update(u) })   // this page's own
// Presence, for every kind: say where this person is in the page, and draw where the others are (their own colours; agents too):
//   canvas.where({ note: 'n3' })                  // any JSON, at most 2 KB; null when they're nowhere in particular
//   canvas.onPresence(people => draw(people))     // [{ id, handle, name, agent, colour, position }]: everyone else on this canvas
//
// A package that declares fileTypes is also the viewer for artifacts of those types: then connect() gives no canvas but `artifact`, the file
// it shows ({ id, title, path, version, text }), handed over by the host because the package says it reads artifacts; another version is a
// new page. A canvas's connect() has `artifact: null`.
//
// Light or dark and CoWork's theme colours arrive before the first paint, in the address's fragment (#theme=…), as CSS variables on :root
// (--text, --muted, --card-bg, --border, --accent, --running …) with data-theme="dark" or "light"; a change of theme arrives as a message.
(() => {
  'use strict'
  const host = window.parent
  const VAR = /^--[a-z0-9-]{1,40}$/

  function applyTheme(t) {
    if (!t || typeof t !== 'object') return
    const root = document.documentElement
    if (t.scheme === 'dark' || t.scheme === 'light') { root.dataset.theme = t.scheme; root.style.colorScheme = t.scheme }
    for (const [k, v] of Object.entries(t.vars || {})) if (VAR.test(k) && typeof v === 'string' && v.length < 200) root.style.setProperty(k, v)
  }
  function themeFromAddress() {
    try {
      const m = /(?:^#|&)theme=([^&]+)/.exec(location.hash)
      if (!m) return null
      const bytes = Uint8Array.from(atob(m[1].replace(/-/g, '+').replace(/_/g, '/')), c => c.charCodeAt(0))
      return JSON.parse(new TextDecoder().decode(bytes))
    } catch { return null }
  }
  let theme = themeFromAddress()
  applyTheme(theme)

  let seq = 0, connecting = null, current = null, people = []
  const waiting = new Map(), listeners = [], updates = [], presences = [], early = []
  const toBase64 = b => { let s = ''; for (let i = 0; i < b.length; i += 0x8000) s += String.fromCharCode(...b.subarray(i, i + 0x8000)); return btoa(s) }
  const fromBase64 = s => Uint8Array.from(atob(s), c => c.charCodeAt(0))
  const send = (type, body) => host.postMessage({ cowork: 'canvas', v: 1, type, ...body }, '*')
  const ask = (type, body) => new Promise((resolve, reject) => { const id = ++seq; waiting.set(id, { resolve, reject }); send(type, { id, ...body }) })

  window.addEventListener('message', e => {
    if (e.source !== host) return
    const m = e.data
    if (!m || m.cowork !== 'canvas') return
    if (m.type === 'result') {
      const w = waiting.get(m.id)
      if (!w) return
      waiting.delete(m.id)
      if (m.ok) w.resolve(m.value)
      else w.reject(Object.assign(new Error(m.error || 'CoWork refused it.'), { stale: !!m.stale, version: m.version, state: m.state }))
    } else if (m.type === 'state') {
      if (current) Object.assign(current, { state: m.state, version: m.version, can: m.can || current.can })
      for (const f of listeners) try { f(m.state, m.version, m.by) } catch (err) { console.error(err) }
    } else if (m.type === 'shared-update' && typeof m.update === 'string') {
      const u = fromBase64(m.update)
      if (!updates.length) early.push(u)                // before the page listens: kept for its first onUpdate
      for (const f of updates) try { f(u) } catch (err) { console.error(err) }
    } else if (m.type === 'presence' && Array.isArray(m.members)) {
      people = m.members
      for (const f of presences) try { f(people) } catch (err) { console.error(err) }
    } else if (m.type === 'theme') {
      theme = m.theme
      if (current) current.theme = theme
      applyTheme(theme)
    }
  })

  window.cowork = Object.freeze({
    /** Connects to the canvas beside the thread: its input, state, version, who's looking (me), the theme and what they may do (can). */
    connect() {
      return connecting ??= ask('connect', {}).then(c => {
        applyTheme(c.theme)
        current = {
          input: c.input, state: c.state, version: c.version, me: c.me, theme: c.theme, can: c.can, canvas: c.canvas, artifact: c.artifact ?? null,
          onState(f) { if (typeof f === 'function') listeners.push(f) },
          write(patch, opts) { return ask('write', { patch, ifVersion: opts && Number.isInteger(opts.ifVersion) ? opts.ifVersion : current.version }) },
          reply(text) { send('reply', { text: String(text ?? '').slice(0, 4000) }) },
          attention(label) { send('attention', { label: label == null ? null : String(label).slice(0, 80) }) },
          where(position) { send('where', { position: position == null ? null : JSON.parse(JSON.stringify(position)) }) },
          onPresence(f) { if (typeof f === 'function') { presences.push(f); f(people) } },
          shared: typeof c.shared === 'string' ? Object.freeze({
            state: fromBase64(c.shared),
            onUpdate(f) { if (typeof f !== 'function') return; updates.push(f); for (const u of early.splice(0)) try { f(u) } catch (err) { console.error(err) } },
            update(u) { if (u instanceof Uint8Array && u.length > 0) send('shared-update', { update: toBase64(u) }) },
          }) : null,
        }
        return current
      })
    },
  })
})()
