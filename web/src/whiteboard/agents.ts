// Agents on the whiteboard (whiteboard slice 2), what the browser needs, pure of the page where it can be: the parts selected on each board (the
// ask box quotes them, decision 12); a part an agent cites in the thread ("[b2]") as a chip that takes you to it, and the parts its open
// questions are about, ringed on the board until a person replies in the thread (decision 13).
import { reactive } from 'vue'

export interface PartInfo { kind: string; label: string }

/** What the board pages share: each open board's selection and its parts' words (live from its shared state), and where a chip asked a board
 *  to go. */
export const boards = reactive({
  selection: {} as Record<number, string[]>,
  parts: {} as Record<number, Record<string, PartInfo>>,
  /** a chip was clicked: this board goes to this part and selects it (`at` tells one click from the next) */
  focus: null as { canvasId: number; part: string; at: number } | null,
  /** the canvas's menu asked a board for something only its page can do: name a version, export the board */
  asked: null as { canvasId: number; what: 'name' | 'png' | 'svg'; at: number } | null,
})

const EMPTY: Record<string, string> = { stroke: 'a drawing', arrow: 'an arrow', section: 'a section', shape: 'a shape', sticky: 'a sticky', image: 'an image' }
/** A part in words, as the server says it (WhiteboardTools.Label): its text, short, or what it is. */
export function partLabel(kind: string, text: string | null | undefined): string {
  const t = (text ?? '').replace(/\s+/g, ' ').trim()
  if (!t) return EMPTY[kind] ?? 'some text'
  return t.length > 48 ? `${t.slice(0, 47).trimEnd()}…` : t
}
/** The words for a board's parts: live from the board when it's open here, else as the server last said. */
export const partsOf = (canvasId: number, fromServer: Record<string, PartInfo> | null | undefined) => boards.parts[canvasId] ?? fromServer ?? null

const PLURAL: Record<string, [string, string]> = {
  section: ['section', 'sections'], sticky: ['sticky', 'stickies'], shape: ['shape', 'shapes'], arrow: ['arrow', 'arrows'], text: ['text', 'texts'], stroke: ['drawing', 'drawings'],
  image: ['image', 'images'],
}

/** What's selected, in words, as the ask box quotes it: a kind with one part by its words, more by how many ("2 stickies and Retry in 1 h"). */
export function selectionWords(ids: string[], parts: Record<string, PartInfo> | null | undefined): string {
  const byKind = new Map<string, string[]>()
  for (const id of ids) { const k = parts?.[id]?.kind ?? 'part'; byKind.set(k, [...(byKind.get(k) ?? []), id]) }
  const said = [...byKind].map(([kind, list]) => list.length === 1 ? (parts?.[list[0]]?.label ?? list[0]) : `${list.length} ${PLURAL[kind]?.[1] ?? 'parts'}`)
  return said.length <= 1 ? said.join('') : `${said.slice(0, -1).join(', ')} and ${said[said.length - 1]}`
}

// ---- cites ----

/** A cite of a part, as the board tools tell agents to write it: "[b2]". Not a markdown link's text ("[b2](…)"). */
const CITE = /\[([snbatk][1-9][0-9]{0,5})\](?!\()/g
/** Where a cite was, in the text that gets rendered: characters markdown and sanitising leave alone, which the chip then replaces. */
const MARK = /\uE002([a-z][0-9]+)\uE003/g

/** A post's text with each board cite marked where it stands, and the parts it cites, each once, in order. */
export function boardCitesOf(body: string): { text: string; ids: string[] } {
  const ids: string[] = []
  const text = body.replace(CITE, (_m, id: string) => { if (!ids.includes(id)) ids.push(id); return `\uE002${id}\uE003` })
  return { text, ids }
}

/** The rendered post with a chip where each cite was. `chip` gives a chip's own safe HTML. */
export const boardChipsInto = (html: string, chip: (id: string) => string) => html.replace(MARK, (_m, id: string) => chip(id))

const esc = (s: string) => s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;')
const BOARD_ICON = '<svg class="board-cite-icon" width="12" height="12" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><rect x="3" y="3" width="18" height="18" rx="3"/><path d="M8 8h3v3H8zM14 13l3 3"/></svg>'

/** A cite as a chip, in place in the post: the part's words (or its id, for one the page doesn't know), a button PostItem listens for. */
export function boardChip(id: string, canvasId: number | null, part: PartInfo | undefined): string {
  const label = part?.label ?? id
  return `<button type="button" class="cite board-cite" data-board-cite="${esc(id)}"${canvasId != null ? ` data-board="${canvasId}"` : ''} title="${esc(`Show ${id} on the board`)}">${BOARD_ICON}${esc(label)}</button>`
}

/** Which of a thread's whiteboards a cite means: the newest that has that part, else the newest. */
export function boardOf(id: string, threadBoards: { id: number; parts: Record<string, PartInfo> | null }[]): number | null {
  for (let i = threadBoards.length - 1; i >= 0; i--) if (threadBoards[i].parts?.[id]) return threadBoards[i].id
  return threadBoards.length ? threadBoards[threadBoards.length - 1].id : null
}

// ---- open questions ----

export interface Said { authorId: number; body: string; kind: string }

/** The parts agents' open questions are about, and whose: a line of an agent's post that asks (has a ?) and cites parts asks about them, until a
 *  person replies in the thread after it. In the order they were asked; a part asked about twice is the latest asker's. */
export function openQuestions(replies: Said[], isAgent: (authorId: number) => boolean): { part: string; agentId: number }[] {
  let open = new Map<string, number>()
  for (const r of replies) {
    if (!isAgent(r.authorId)) { if (r.kind === 'text') open = new Map(); continue }
    if (r.kind !== 'text') continue
    for (const line of r.body.split('\n')) {
      if (!line.includes('?')) continue
      for (const id of boardCitesOf(line).ids) { open.delete(id); open.set(id, r.authorId) }
    }
  }
  return [...open].map(([part, agentId]) => ({ part, agentId }))
}

// ---- an agent's step ----

export interface BoardStep { step: string; agentId: number; summary: string; at: number; undoneBy: number | null; undoneAt: number | null }

/** How long the bar under the board offers to take an agent's latest step back. */
export const STEP_SHOWN_MS = 2 * 60 * 60 * 1000

/** The step the bar under the board is about: the agent's latest, while it's recent and this browser hasn't closed it. */
export function stepToShow(steps: BoardStep[] | undefined, now: number, closed: Set<string>): BoardStep | null {
  const s = steps?.[0]
  if (!s || closed.has(s.step)) return null
  return now - Math.max(s.at, s.undoneAt ?? 0) < STEP_SHOWN_MS ? s : null
}
