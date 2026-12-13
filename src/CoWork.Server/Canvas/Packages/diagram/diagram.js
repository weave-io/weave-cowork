// Diagram's view: a flowchart drawn from Mermaid-style text (flowchart.js), with the canvas SDK. As its own kind, the text is the canvas's
// state ({ source }) and it's drawn again whenever anyone changes it; as the viewer for a .mmd artifact, the canvas host hands it the file
// (connect's `artifact`), and another version is a new page. Text it can't draw says why, with the line, and shows the text as it is.
(async () => {
  const root = document.getElementById('diagram')
  const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c])
  const F = globalThis.CoworkFlowchart
  const ctx = document.createElement('canvas').getContext('2d')
  const font = () => `13px ${getComputedStyle(document.body).fontFamily}`
  const measure = t => { if (!ctx) return t.length * 7.2; ctx.font = font(); return ctx.measureText(t).width }
  const small = t => { if (!ctx) return t.length * 6.6; ctx.font = `12px ${getComputedStyle(document.body).fontFamily}`; return ctx.measureText(t).width }

  const canvas = await cowork.connect()
  const agent = canvas.canvas?.openedBy?.agent ? canvas.canvas.openedBy.handle : null

  function draw(source, foot) {
    root.removeAttribute('aria-busy')
    let body
    try {
      const g = F.parse(source)
      body = g.nodes.length
        ? `<div class="sheet" data-testid="diagram" data-nodes="${g.nodes.length}" data-edges="${g.edges.length}">${F.render(F.layout(g, measure), small)}</div>`
        : '<p class="empty" data-testid="diagram-empty">Nothing to draw yet.</p>'
    } catch (e) {
      body = `<div class="err" role="alert" data-testid="diagram-error"><b>Couldn't draw this diagram</b><span>${e.line ? `Line ${e.line}: ` : ''}${esc(e.message)}</span></div><pre>${esc(source)}</pre>`
    }
    root.innerHTML = `${body}<p class="src" data-testid="diagram-source">${foot}</p>`
    fit()
  }
  // a wide diagram shrinks to fit, but no further than 85%; past that, it scrolls sideways
  function fit() {
    const sheet = root.querySelector('.sheet'), svg = sheet?.querySelector('svg')
    if (!svg) return
    const w = Number(svg.getAttribute('width')), h = Number(svg.getAttribute('height')), s = Math.min(1, Math.max(0.85, (sheet.clientWidth - 4) / w))
    svg.style.width = `${Math.round(w * s)}px`; svg.style.height = `${Math.round(h * s)}px`
    sheet.classList.toggle('wide', w * s > sheet.clientWidth)
  }
  addEventListener('resize', fit)

  if (canvas.artifact) {
    const name = String(canvas.artifact.path ?? '').split('/').pop()
    draw(canvas.artifact.text ?? '', `from <span class="mono">${esc(name)}</span> · drawn by the Diagram package`)
  } else {
    const foot = () => `drawn by the Diagram package${agent ? ` · ${esc(agent)} keeps it up to date` : ''}`
    draw(canvas.state?.source ?? '', foot())
    canvas.onState(s => draw(s?.source ?? '', foot()))
  }
})()
