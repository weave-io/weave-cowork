// Diagram's flowcharts: Mermaid-style text parsed, laid out in layers and drawn as SVG, with no library (the frame can't reach the network, and
// the package stays small). It reads a subset of Mermaid's flowchart syntax:
//   flowchart TD | TB | BT | LR | RL   (or graph …)
//   id[box]  id(rounded)  id([stadium])  id[[box]]  id[(rounded)]  id{decision}  id{{decision}}  id((circle))  id>flag]   "quoted text" too
//   a --> b   a --- b   a -.-> b   a -.- b   a ==> b   a === b   a --o b   a --x b   a -->|label| b   a -- label --> b   a & b --> c
//   chains (a --> b --> c), several statements on a line with ;, %% comments; subgraph, end, classDef, class, style, click are skipped.
// The layout is a small layered one: cycles broken, longest-path ranks, a waypoint on each rank a long edge crosses, barycentre ordering,
// then positions pulled towards their neighbours without overlapping. Exposed as globalThis.CoworkFlowchart = { parse, layout, render }.
(() => {
  'use strict'
  const MAX_NODES = 200, MAX_EDGES = 400

  class FlowchartError extends Error { constructor(line, message) { super(message); this.line = line } }

  // ---- parse ----
  const SHAPES = [
    ['(((', ')))', 'circle'], ['((', '))', 'circle'], ['([', '])', 'stadium'], ['[[', ']]', 'box'], ['[(', ')]', 'rounded'], ['[/', '/]', 'box'],
    ['[\\', '\\]', 'box'], ['{{', '}}', 'decision'], ['[', ']', 'box'], ['(', ')', 'rounded'], ['{', '}', 'decision'], ['>', ']', 'box'],
  ]
  const SKIP = /^(subgraph|end|classDef|class|style|linkStyle|click|direction|accTitle|accDescr)\b/
  const unquote = t => { t = t.trim(); return t.length > 1 && t[0] === '"' && t.endsWith('"') ? t.slice(1, -1) : t }

  function parse(text) {
    const nodes = new Map(), edges = []
    let dir = null
    String(text ?? '').replace(/\r/g, '').split('\n').forEach((raw, i) => {
      const line = i + 1
      for (const st of raw.replace(/%%.*$/, '').split(';').map(x => x.trim()).filter(Boolean)) {
        if (dir === null) {
          const h = /^(flowchart|graph)(?:\s+(TD|TB|BT|LR|RL))?$/i.exec(st)
          if (!h) throw new FlowchartError(line, 'start with "flowchart TD" (top to bottom) or "flowchart LR" (left to right)')
          dir = (h[2] ?? 'TD').toUpperCase(); if (dir === 'TB') dir = 'TD'
          continue
        }
        if (SKIP.test(st)) continue
        statement(st, line, nodes, edges)
      }
    })
    if (dir === null) dir = 'TD'
    if (nodes.size > MAX_NODES) throw new FlowchartError(null, `a diagram has at most ${MAX_NODES} nodes`)
    if (edges.length > MAX_EDGES) throw new FlowchartError(null, `a diagram has at most ${MAX_EDGES} edges`)
    return { dir, nodes: [...nodes.values()], edges }
  }

  function statement(s, line, nodes, edges) {
    let pos = 0
    const ws = () => { while (s[pos] === ' ' || s[pos] === '\t') pos++ }
    const fail = what => { throw new FlowchartError(line, what) }
    function node() {
      ws()
      const m = /^[A-Za-z0-9_]+(?:-[A-Za-z0-9_]+)*/.exec(s.slice(pos))
      if (!m) fail(pos < s.length ? `expected a node at "${s.slice(pos, pos + 16)}"` : 'expected a node after the edge')
      const id = m[0]; pos += id.length
      let label = null, shape = 'box'
      for (const [open, close, sh] of SHAPES) {
        if (!s.startsWith(open, pos)) continue
        const end = s.indexOf(close, pos + open.length)
        if (end < 0) fail(`"${id}${open}" isn't closed with ${close}`)
        label = unquote(s.slice(pos + open.length, end)); shape = sh; pos = end + close.length
        break
      }
      const cls = /^:::[A-Za-z0-9_-]+/.exec(s.slice(pos)); if (cls) pos += cls[0].length
      const known = nodes.get(id)
      if (!known) nodes.set(id, { id, label: label ?? id, shape })
      else if (label !== null) Object.assign(known, { label, shape })
      return id
    }
    function group() { const ids = [node()]; for (;;) { ws(); if (s[pos] !== '&') return ids; pos++; ids.push(node()) } }
    function edge() {
      ws()
      const r = s.slice(pos)
      let m = /^(--|==|-\.)\s+(.+?)\s+(-{2,}>|-{3,}|={2,}>|={3,}|\.-+>|\.-+)/.exec(r)
      if (m) { pos += m[0].length; return { style: m[1] === '==' ? 'thick' : m[1] === '-.' ? 'dotted' : 'solid', arrow: m[3].endsWith('>'), label: unquote(m[2]) } }
      m = /^<?(-\.+->|-\.+-|-{2,}>|={2,}>|-{2,}[ox](?![A-Za-z0-9_])|={2,}[ox](?![A-Za-z0-9_])|-{3,}|={3,})/.exec(r)
      if (!m) return null
      pos += m[0].length
      const op = m[0], e = { style: op.includes('.') ? 'dotted' : op.includes('=') ? 'thick' : 'solid', arrow: /[>ox]$/.test(op), label: null }
      ws()
      if (s[pos] === '|') { const end = s.indexOf('|', pos + 1); if (end < 0) fail('an edge label is closed with |'); e.label = unquote(s.slice(pos + 1, end)); pos = end + 1 }
      return e
    }
    let from = group()
    for (;;) {
      const e = edge()
      if (!e) break
      const to = group()
      for (const a of from) for (const b of to) edges.push({ from: a, to: b, ...e })
      from = to
    }
    ws()
    if (pos < s.length) fail(`didn't understand "${s.slice(pos, pos + 20)}"`)
  }

  // ---- layout ----
  const LINE = 17
  function size(n, measure) {
    const lines = String(n.label).split(/<br\s*\/?>/i)
    const tw = Math.max(...lines.map(l => measure(l))), th = lines.length * LINE
    switch (n.shape) {
      case 'decision': return { w: Math.max(tw * 1.25 + 44, 84), h: Math.max(th * 1.6 + 28, 60), lines }
      case 'circle': { const d = Math.max(tw + 28, th + 28, 52); return { w: d, h: d, lines } }
      case 'stadium': return { w: Math.max(tw + 44, 64), h: th + 20, lines }
      default: return { w: Math.max(tw + 30, 64), h: th + 20, lines }
    }
  }

  function layout(g, measure = t => t.length * 7.2) {
    const horizontal = g.dir === 'LR' || g.dir === 'RL'
    const N = new Map(g.nodes.map((n, i) => [n.id, { ...n, ...size(n, measure), order: i, dummy: false }]))
    // break cycles: an edge back to a node still on the DFS path points the other way while ranking
    const out = new Map([...N.keys()].map(k => [k, []]))
    g.edges.forEach((e, i) => { if (e.from !== e.to) out.get(e.from).push({ to: e.to, i }) })
    const state = new Map(), back = new Set()
    const visit = (k) => { state.set(k, 1); for (const { to, i } of out.get(k)) { if (state.get(to) === 1) back.add(i); else if (!state.get(to)) visit(to) } state.set(k, 2) }
    for (const k of N.keys()) if (!state.get(k)) visit(k)
    const dag = g.edges.map((e, i) => back.has(i) ? { from: e.to, to: e.from } : { from: e.from, to: e.to }).filter(e => e.from !== e.to)
    // ranks: longest path from the sources
    const rank = new Map([...N.keys()].map(k => [k, 0]))
    for (let changed = true, guard = 0; changed && guard < N.size + 1; guard++) {
      changed = false
      for (const e of dag) if (rank.get(e.to) < rank.get(e.from) + 1) { rank.set(e.to, rank.get(e.from) + 1); changed = true }
    }
    // waypoints: a dummy on each rank a long edge crosses
    const chains = g.edges.map((e, i) => {
      const [a, b] = back.has(i) ? [e.to, e.from] : [e.from, e.to]
      const path = [a]
      for (let r = rank.get(a) + 1; r < rank.get(b); r++) {
        const id = `\u0000${i}:${r}`
        N.set(id, { id, w: 0, h: 0, dummy: true, order: N.size }); rank.set(id, r); path.push(id)
      }
      path.push(b)
      return back.has(i) ? path.reverse() : path
    })
    const ranks = []
    for (const [k, r] of rank) (ranks[r] ??= []).push(k)
    for (const r of ranks) r.sort((x, y) => N.get(x).order - N.get(y).order)
    const links = []
    for (const p of chains) for (let j = 0; j + 1 < p.length; j++) links.push(rank.get(p[j]) < rank.get(p[j + 1]) ? [p[j], p[j + 1]] : [p[j + 1], p[j]])
    const up = new Map([...N.keys()].map(k => [k, []])), down = new Map([...N.keys()].map(k => [k, []]))
    for (const [a, b] of links) if (a !== b) { down.get(a).push(b); up.get(b).push(a) }
    // order within ranks: barycentres, down then up
    const pos = new Map()
    const index = () => ranks.forEach(r => r.forEach((k, i) => pos.set(k, i)))
    index()
    const bary = (k, nb) => { const ns = nb.get(k); return ns.length ? ns.reduce((s, x) => s + pos.get(x), 0) / ns.length : pos.get(k) }
    for (let it = 0; it < 8; it++) {
      const seq = it % 2 === 0 ? ranks.slice(1) : ranks.slice(0, -1).reverse()
      for (const r of seq) { const b = new Map(r.map(k => [k, bary(k, it % 2 === 0 ? up : down)])); r.sort((x, y) => b.get(x) - b.get(y)); r.forEach((k, i) => pos.set(k, i)) }
    }
    // across a rank: sizes along the cross axis; along: each rank as thick as its thickest node
    const cross = k => { const n = N.get(k); return n.dummy ? 8 : horizontal ? n.h : n.w }
    const along = k => { const n = N.get(k); return n.dummy ? 0 : horizontal ? n.w : n.h }
    const GAP = horizontal ? 22 : 30, RANK_GAP = horizontal ? 70 : 54
    const c = new Map()
    for (const r of ranks) { let x = 0; for (const k of r) { c.set(k, x + cross(k) / 2); x += cross(k) + GAP } }
    const settle = (r, want) => {
      // keep the order, no overlaps, as near to what each wants as can be: push right, then push left, and meet in the middle
      const a = r.map(k => want.get(k)), b = [...a]
      for (let i = 1; i < r.length; i++) a[i] = Math.max(a[i], a[i - 1] + (cross(r[i - 1]) + cross(r[i])) / 2 + GAP)
      for (let i = r.length - 2; i >= 0; i--) b[i] = Math.min(b[i], b[i + 1] - (cross(r[i + 1]) + cross(r[i])) / 2 - GAP)
      r.forEach((k, i) => c.set(k, (a[i] + b[i]) / 2))
      for (let i = 1; i < r.length; i++) { const min = c.get(r[i - 1]) + (cross(r[i - 1]) + cross(r[i])) / 2 + GAP; if (c.get(r[i]) < min) c.set(r[i], min) }
    }
    for (let it = 0; it < 12; it++) {
      const seq = it % 2 === 0 ? ranks.slice(1) : ranks.slice(0, -1).reverse()
      for (const r of seq) {
        const nb = it % 2 === 0 ? up : down
        settle(r, new Map(r.map(k => { const ns = nb.get(k); return [k, ns.length ? ns.reduce((s, x) => s + c.get(x), 0) / ns.length : c.get(k)] })))
      }
    }
    const depth = ranks.map(r => Math.max(0, ...r.map(along)))
    const at = []; let y = 0
    for (let i = 0; i < ranks.length; i++) { at[i] = y + depth[i] / 2; y += depth[i] + RANK_GAP }
    const flip = g.dir === 'BT' || g.dir === 'RL', total = y - RANK_GAP
    const M = 16, left = Math.min(...[...N.keys()].map(x => c.get(x) - cross(x) / 2))
    const place = new Map()
    for (const k of N.keys()) {
      const cc = c.get(k) - left + M
      const aa = (flip ? total - at[rank.get(k)] : at[rank.get(k)]) + M
      place.set(k, horizontal ? { x: aa, y: cc } : { x: cc, y: aa })
    }
    const nodes = g.nodes.map(n => { const m = N.get(n.id), p = place.get(n.id); return { id: n.id, label: n.label, shape: n.shape, lines: m.lines, x: p.x, y: p.y, w: m.w, h: m.h } })
    const byId = new Map(nodes.map(n => [n.id, n]))
    const edges = g.edges.map((e, i) => {
      const pts = chains[i].map(k => place.get(k))
      if (e.from === e.to) {           // a loop: out and back on the node's right
        const n = byId.get(e.from), x = n.x + n.w / 2, y0 = n.y
        return { ...e, points: [{ x, y: y0 - 8 }, { x: x + 26, y: y0 - 14 }, { x: x + 26, y: y0 + 14 }, { x, y: y0 + 8 }] }
      }
      const a = byId.get(e.from), b = byId.get(e.to)
      pts[0] = clip(a, pts[1]); pts[pts.length - 1] = clip(b, pts[pts.length - 2])
      return { ...e, points: pts }
    })
    let W = 0, H = 0
    for (const n of nodes) { W = Math.max(W, n.x + n.w / 2); H = Math.max(H, n.y + n.h / 2) }
    for (const e of edges) for (const p of e.points) { W = Math.max(W, p.x); H = Math.max(H, p.y) }
    return { dir: g.dir, nodes, edges, width: Math.ceil(W + M), height: Math.ceil(H + M) }
  }

  // where the line from a node's centre towards p leaves its shape
  function clip(n, p) {
    const dx = p.x - n.x, dy = p.y - n.y
    if (!dx && !dy) return { x: n.x, y: n.y }
    let t
    if (n.shape === 'decision') t = 1 / (Math.abs(dx) / (n.w / 2) + Math.abs(dy) / (n.h / 2))
    else if (n.shape === 'circle') t = (n.w / 2) / Math.hypot(dx, dy)
    else t = Math.min(dx ? (n.w / 2) / Math.abs(dx) : Infinity, dy ? (n.h / 2) / Math.abs(dy) : Infinity)
    return { x: n.x + dx * t, y: n.y + dy * t }
  }

  // ---- render ----
  const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c])
  const f = v => Math.round(v * 10) / 10
  function curve(pts) {
    if (pts.length === 2) return `M${f(pts[0].x)},${f(pts[0].y)} L${f(pts[1].x)},${f(pts[1].y)}`
    let d = `M${f(pts[0].x)},${f(pts[0].y)}`
    for (let i = 0; i + 1 < pts.length; i++) {
      const p0 = pts[i - 1] ?? pts[i], p1 = pts[i], p2 = pts[i + 1], p3 = pts[i + 2] ?? p2
      d += ` C${f(p1.x + (p2.x - p0.x) / 6)},${f(p1.y + (p2.y - p0.y) / 6)} ${f(p2.x - (p3.x - p1.x) / 6)},${f(p2.y - (p3.y - p1.y) / 6)} ${f(p2.x)},${f(p2.y)}`
    }
    return d
  }
  function middle(pts) {
    let len = 0; const seg = []
    for (let i = 0; i + 1 < pts.length; i++) { const l = Math.hypot(pts[i + 1].x - pts[i].x, pts[i + 1].y - pts[i].y); seg.push(l); len += l }
    let half = len / 2
    for (let i = 0; i < seg.length; i++) { if (half <= seg[i]) { const t = seg[i] ? half / seg[i] : 0; return { x: pts[i].x + (pts[i + 1].x - pts[i].x) * t, y: pts[i].y + (pts[i + 1].y - pts[i].y) * t } } half -= seg[i] }
    return pts[0]
  }
  function text(lines, x, y) {
    const top = y - (lines.length - 1) * LINE / 2
    return `<text x="${f(x)}" y="${f(top)}">${lines.map((l, i) => `<tspan x="${f(x)}" dy="${i ? LINE : 0}">${esc(l)}</tspan>`).join('')}</text>`
  }
  function shape(n) {
    const x = n.x - n.w / 2, y = n.y - n.h / 2
    switch (n.shape) {
      case 'decision': return `<path d="M${f(n.x)},${f(y)} L${f(x + n.w)},${f(n.y)} L${f(n.x)},${f(y + n.h)} L${f(x)},${f(n.y)} Z"/>`
      case 'circle': return `<circle cx="${f(n.x)}" cy="${f(n.y)}" r="${f(n.w / 2)}"/>`
      case 'stadium': return `<rect x="${f(x)}" y="${f(y)}" width="${f(n.w)}" height="${f(n.h)}" rx="${f(n.h / 2)}"/>`
      case 'rounded': return `<rect x="${f(x)}" y="${f(y)}" width="${f(n.w)}" height="${f(n.h)}" rx="12"/>`
      default: return `<rect x="${f(x)}" y="${f(y)}" width="${f(n.w)}" height="${f(n.h)}" rx="6"/>`
    }
  }
  function render(l, measure = t => t.length * 6.6) {
    const label = l.nodes.map(n => n.label).join(', ')
    const edges = l.edges.map(e => `<path class="e ${e.style}" d="${curve(e.points)}"${e.arrow ? ' marker-end="url(#cw-arrow)"' : ''}/>`).join('')
    const labels = l.edges.filter(e => e.label).map(e => {
      const m = middle(e.points), w = measure(e.label) + 10
      return `<g class="el"><rect x="${f(m.x - w / 2)}" y="${f(m.y - 10)}" width="${f(w)}" height="20" rx="4"/>${text([e.label], m.x, m.y)}</g>`
    }).join('')
    const nodes = l.nodes.map(n => `<g class="n ${n.shape}" data-node="${esc(n.id)}">${shape(n)}${text(n.lines, n.x, n.y)}</g>`).join('')
    return `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 ${l.width} ${l.height}" width="${l.width}" height="${l.height}" role="img" aria-label="A diagram: ${esc(label)}">` +
      '<defs><marker id="cw-arrow" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="7" markerHeight="7" orient="auto-start-reverse"><path d="M0,0 L10,5 L0,10 z"/></marker></defs>' +
      `<g class="edges">${edges}</g><g class="nodes">${nodes}</g><g class="labels">${labels}</g></svg>`
  }

  globalThis.CoworkFlowchart = Object.freeze({ parse, layout, render, FlowchartError })
})()
