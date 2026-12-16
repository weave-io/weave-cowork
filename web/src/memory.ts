import { get, post, put, del } from './api'

// Memory (Agents; memory, slice 1): what agents carry from one thread to the next, in layers. This slice has a project's memory (every agent in
// the project starts with it) and an agent's own (told by whoever answers for it). A memory was told by a person or learned by an agent; a learned
// one lasts some days of use, told ones until someone forgets them. Words: memory, told, learned; never "note".

export type MemoryLayer = 'project' | 'agent'

export interface MemoryItem {
  id: string; layer: MemoryLayer; ownerId: number; kind: 'told' | 'learned'; text: string; how: string | null; createdAt: number
  savedBy: { id: number; name: string | null }; toldBy: { id: number; name: string | null } | null
  /** where it was learned: only to someone who may see that thread */
  threadId: number | null; channelId?: number | null; threadTitle: string | null
  lifetime: number | null; daysLeft: number | null; relearned: number; uses: number
}
export interface LayerSummary { layer: MemoryLayer; ownerId: number; name: string; count: number; cap: number; tokens: number; canAdd: boolean; canChange: boolean }
export interface LayerPage { summary: LayerSummary; memories: MemoryItem[] }
export interface StartedWith {
  budget: number
  agents: { agentId: number; handle: string; started: boolean; loadedAt: number | null; tokens: number; leftOut: number; forgottenSince: number
    memories: { layer: MemoryLayer; ownerId: number; layerName: string | null; memory: MemoryItem }[] }[]
}
/** A memory's card in a thread (a post of kind memory): which memory, where it was kept, and where it stands. */
export interface MemoryCardMeta {
  id: string; layer: MemoryLayer; ownerId: number; ownerName: string | null; kind: 'told' | 'learned'; how: string | null; toldBy: number | null
  replaces: string | null; learnedAgain: boolean; lifetime: number | null; state: 'kept' | 'forgotten' | 'replaced'
}

export const loadLayers = () => get<{ layers: LayerSummary[]; budget: number }>('/memory')
export const loadLayer = (layer: MemoryLayer, ownerId: number) => get<LayerPage>(`/memory/${layer}/${ownerId}`)
export const loadStartedWith = (threadId: number) => get<StartedWith>(`/threads/${threadId}/memory`)
export const addMemory = (layer: MemoryLayer, ownerId: number, text: string) => post<{ id: string; alreadyKnown: boolean }>('/memory', { layer, ownerId, text })
export const editMemory = (id: string, text: string) => put(`/memory/${id}`, { text })
export const forgetMemory = (id: string) => del(`/memory/${id}`)
export const undoMemory = (id: string) => post(`/memory/${id}/undo`)
export const restoreMemory = (id: string) => post(`/memory/${id}/restore`)

export const MAX_LENGTH = 400

/** A layer's heading: "Checkout app's memory", "fixer's own memory". */
export const layerTitle = (layer: MemoryLayer, name: string) => layer === 'project' ? `${name}'s memory` : `${name}'s own memory`

/** What the page says a layer is for. */
export function layerAbout(layer: MemoryLayer, name: string): string {
  return layer === 'project'
    ? `Every agent in ${name} starts with these. Anyone in the project can edit or forget one. Agents save straight away, with Undo.`
    : `Only what whoever answers for ${name} told it: its craft and where it runs. What ${name} learns goes to the project where it learned it, so nothing it learns in one project reaches another.`
}

/** How long a memory lasts, in words: told ones until someone forgets them; learned ones the days of use they have left. */
export function lifeLine(m: Pick<MemoryItem, 'kind' | 'lifetime' | 'daysLeft' | 'relearned'>): string {
  if (m.kind === 'told' || m.lifetime == null) return 'kept until someone forgets it'
  const left = Math.max(0, m.daysLeft ?? m.lifetime)
  const days = left === 0 ? 'last day of use' : `${left} of ${m.lifetime} days of use left`
  return m.relearned > 0 ? `${days} · learned again, kept longer` : days
}

/** How full the days-of-use bar is, in fifths (0 to 5); null for a told memory, which has no bar. */
export function lifeBars(m: Pick<MemoryItem, 'kind' | 'lifetime' | 'daysLeft'>): number | null {
  if (m.kind === 'told' || m.lifetime == null) return null
  const left = Math.max(0, m.daysLeft ?? m.lifetime)
  return Math.max(left > 0 ? 1 : 0, Math.round(5 * left / m.lifetime))
}

/** "3 of 40 · about 210 tokens" */
export const countLine = (s: Pick<LayerSummary, 'count' | 'cap' | 'tokens'>) => `${s.count} of ${s.cap} · about ${s.tokens.toLocaleString('en-GB')} tokens`

/** "4 memories · about 310 of 2,000 tokens" */
export const tokensLine = (count: number, tokens: number, budget: number) =>
  `${count} ${count === 1 ? 'memory' : 'memories'} · about ${tokens.toLocaleString('en-GB')} of ${budget.toLocaleString('en-GB')} tokens`

/** How full the budget is, as a percentage for the meter. */
export const budgetPercent = (tokens: number, budget: number) => budget > 0 ? Math.min(100, Math.round(100 * tokens / budget)) : 0

/** The memories an agent started with, grouped by layer in the order they first appear (project before the agent's own, as loaded). */
export function byLayer<T extends { layerName: string | null }>(memories: T[]): { name: string; memories: T[] }[] {
  const groups: { name: string; memories: T[] }[] = []
  for (const m of memories) {
    const name = m.layerName ?? 'Memory'
    const g = groups.find(x => x.name === name)
    if (g) g.memories.push(m); else groups.push({ name, memories: [m] })
  }
  return groups
}

/** "Rosa · 16 Dec 2026" */
export const savedLine = (name: string | null | undefined, at: number) =>
  `${name ?? 'someone'} · ${new Date(at).toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' })}`

/** The card's first line: "fixer remembered for Checkout app", or "fixer remembered what Sam said for Checkout app". */
export function cardLine(agent: string, m: Pick<MemoryCardMeta, 'kind' | 'ownerName'>, toldBy: string | null): string {
  const where = m.ownerName ?? 'the project'
  return m.kind === 'told' ? `${agent} remembered what ${toldBy ?? 'someone'} said for ${where}` : `${agent} remembered for ${where}`
}

/** The tabs of the memory page: projects by name, then one for agents (when there are any to see). */
export function memoryTabs(layers: LayerSummary[]): { key: string; label: string; count: number }[] {
  const projects = layers.filter(l => l.layer === 'project').map(l => ({ key: `project-${l.ownerId}`, label: l.name, count: l.count }))
  const agents = layers.filter(l => l.layer === 'agent')
  return agents.length ? [...projects, { key: 'agents', label: 'Agents', count: agents.reduce((n, a) => n + a.count, 0) }] : projects
}
