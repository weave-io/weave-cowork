import { get, post, put, del } from './api'
import type { ThreadSummary } from './types'

// Memory (Agents; memory, slices 1 to 4): what agents carry from one thread to the next, in layers: Lumen Labs' (the server's: every agent
// everywhere starts with it; only admins keep what goes in, and agents and people suggest), a project's memory (every agent in the
// project starts with it), a channel's own (what was learned in a private channel or a group message: only its people see it, only its threads
// start with it), an agent's own (told by whoever answers for it), and yours (only you ever see it: what you told agents, and what they learned
// in your direct messages). A thread off the record saves nothing new. A memory was told by a person or learned by an agent; a learned one lasts some days of use, told ones
// until someone forgets them. Words: memory, told, learned; never "note".

export type MemoryLayer = 'server' | 'project' | 'channel' | 'agent' | 'person'
export type Learn = 'keep' | 'ask' | 'never'

export interface MemoryItem {
  id: string; layer: MemoryLayer; ownerId: number; kind: 'told' | 'learned'; text: string; how: string | null; createdAt: number
  savedBy: { id: number; name: string | null }; toldBy: { id: number; name: string | null } | null
  /** where it was learned: only to someone who may see that thread */
  threadId: number | null; channelId?: number | null; threadTitle: string | null
  lifetime: number | null; daysLeft: number | null; relearned: number; uses: number; state?: 'kept' | 'suggested' | 'forgotten' | 'replaced'
}
/** A layer as the page lists it. A channel's is named by the channel ("#payments-incident") or, for a group message (group), by its people. */
export interface LayerSummary { layer: MemoryLayer; ownerId: number; name: string; group?: boolean; count: number; cap: number; tokens: number; canAdd: boolean; canChange: boolean; canKeep?: boolean; saves?: 'now' | 'suggest' | 'off' | null }
/** Where a memory may move, and if not, why: a channel's memory is offered its project, which it may move to only when everyone there may see the
 * channel; yours, the project it was learned in and Lumen Labs'; a project's, Lumen Labs'. Into Lumen Labs', anyone but an admin suggests (suggest). */
export interface MemoryMove { layer: MemoryLayer; ownerId: number; name: string; allowed: boolean; why: string | null; suggest?: boolean }
/** A memory that waits to be kept, shown only to whoever may keep it, with the memories it takes the place of once kept (those they may see). */
export interface WaitingMemory {
  memory: MemoryItem; learnedInTwoProjects: boolean
  takesThePlaceOf: { id: string; layer: MemoryLayer; ownerId: number; name: string | null; text: string; state: string; createdAt: number; savedBy: string | null }[]
}
export interface LayerPage { summary: LayerSummary; memories: MemoryItem[]; waiting?: WaitingMemory[] }
/** What of your own memory an agent started with: only ever yours, and only shown to you. */
export interface StartedWithYours { tokens: number; leftOut: number; forgottenSince: number; alone: boolean; memories: MemoryItem[] }
export interface StartedWith {
  budget: number
  agents: { agentId: number; handle: string; started: boolean; loadedAt: number | null; tokens: number; leftOut: number; forgottenSince: number
    memories: { layer: MemoryLayer; ownerId: number; layerName: string | null; memory: MemoryItem }[]; yours?: StartedWithYours }[]
}
/** One of your memories on Memory › Yours: where it was learned and last used, and whether it may go into shared threads. */
export interface YourMemory {
  memory: MemoryItem; shared: boolean; learnedIn: string[]; waiting: boolean
  lastUsed: { threadId: number | null; channelId: number | null; threadTitle: string | null; at: number; alone: boolean } | null
}
export interface YoursPage { summary: LayerSummary; memories: YourMemory[]; waiting: YourMemory[]; learn: Learn }
/** A save to your own memory in a thread: a card only you see. */
export interface YourCard {
  id: string; agentId: number; kind: 'told' | 'learned'; text: string; how: string | null; state: 'kept' | 'suggested' | 'forgotten' | 'replaced'
  shared: boolean; createdAt: number; toldBy: number | null; direct: boolean
}
/** A memory's card in a thread (a post of kind memory): which memory, where it was kept, and where it stands. */
export interface MemoryCardMeta {
  id: string; layer: MemoryLayer; ownerId: number; ownerName: string | null; kind: 'told' | 'learned'; how: string | null; toldBy: number | null
  replaces: string | null; learnedAgain: boolean; lifetime: number | null; state: 'kept' | 'forgotten' | 'replaced'
}

export const loadLayers = () => get<{ layers: LayerSummary[]; budget: number; mode?: 'on' | 'paused' | 'off' }>('/memory')
export const loadLayer = (layer: MemoryLayer, ownerId: number) => get<LayerPage>(`/memory/${layer}/${ownerId}`)
export const loadStartedWith = (threadId: number) => get<StartedWith>(`/threads/${threadId}/memory`)
export const addMemory = (layer: MemoryLayer, ownerId: number, text: string) => post<{ id: string; alreadyKnown: boolean }>('/memory', { layer, ownerId, text })
export const editMemory = (id: string, text: string) => put(`/memory/${id}`, { text })
export const forgetMemory = (id: string) => del(`/memory/${id}`)
export const undoMemory = (id: string) => post(`/memory/${id}/undo`)
export const restoreMemory = (id: string) => post(`/memory/${id}/restore`)
export const loadMoves = (id: string) => get<{ moves: MemoryMove[] }>(`/memory/${id}/moves`)
export const moveMemory = (id: string, layer: MemoryLayer, ownerId: number) => post(`/memory/${id}/move`, { layer, ownerId })
export const loadYours = (me: number) => get<YoursPage>(`/memory/person/${me}`)
export const loadYourCards = (threadId: number) => get<{ cards: YourCard[] }>(`/threads/${threadId}/memory/yours`)
export const keepMemory = (id: string) => post(`/memory/${id}/keep`)
/** Where a suggestion came from, in a line: "Checkout app · researcher, 9 Dec". */
export const fromLine = (f: WaitingMemory['takesThePlaceOf'][number]) =>
  `${f.name ?? 'a project'} · ${f.savedBy ?? 'someone'}, ${new Date(f.createdAt).toLocaleDateString('en-GB', { day: 'numeric', month: 'short' })}`
export const markShared = (id: string, shared: boolean) => put(`/memory/${id}/shared`, { shared })
export const setLearn = (learn: Learn) => put('/memory/settings', { learn })
export const forgetEverything = () => del('/me/memory')
export const EXPORT_URL = '/api/me/memory/export'

/** "What agents learn about you": the choices, the default first. */
export const LEARN_CHOICES: { value: Learn; label: string }[] = [
  { value: 'ask', label: 'Ask me first' }, { value: 'keep', label: 'Keep it, with Undo' }, { value: 'never', label: 'Never' },
]

/** Where one of yours was last used: "Review the refunds PR (shared thread)" or "your direct message (only you)". */
export function lastUsedLine(u: YourMemory['lastUsed']): string {
  if (!u) return 'Not used yet'
  const where = u.threadTitle ? `“${u.threadTitle}”` : 'a thread'
  return `Last used in ${where} (${u.alone ? 'only you' : 'a shared thread you started'})`
}

/** The first line of a card for a save to your own memory: "reviewer remembered what you said, for you". */
export function yourCardLine(agent: string, c: Pick<YourCard, 'kind' | 'state'>): string {
  if (c.state === 'suggested') return `${agent} would like to remember this, for you`
  return c.kind === 'told' ? `${agent} remembered what you said, for you` : `${agent} remembered, for you`
}

export const MAX_LENGTH = 400

/** "Lumen Labs'", "Checkout app's". */
export const possessive = (name: string) => name.endsWith('s') ? `${name}'` : `${name}'s`

/** A layer's heading: "Lumen Labs' memory", "Checkout app's memory", "#payments-incident's memory", "Group message's memory", "fixer's own memory". */
export function layerTitle(layer: MemoryLayer, name: string): string {
  if (layer === 'person') return 'Your memory'
  if (layer === 'channel') return name.startsWith('#') ? `${possessive(name)} memory` : 'Group message’s memory'
  return layer === 'project' || layer === 'server' ? `${possessive(name)} memory` : `${name}'s own memory`
}

/** Where a memory may move, as the Move menu says it: "Lumen Labs · an admin agrees" when it only suggests it. */
export const moveLabel = (to: Pick<MemoryMove, 'name' | 'suggest' | 'layer'>) => to.layer === 'person' ? 'Just you' : to.suggest ? `${to.name} · an admin agrees` : to.name

/** What a toast says once a memory moved: "Moved to Checkout app's memory." or, for a suggestion, that it waits for an admin. */
export const movedLine = (to: Pick<MemoryMove, 'name' | 'suggest' | 'layer'>) => to.suggest
  ? `Suggested for ${possessive(to.name)} memory: it waits for an admin to keep it.`
  : `Moved to ${to.layer === 'person' ? 'your own memory' : `${possessive(to.name)} memory`}.`

/** Whether a layer's forgotten memories are gone for good (their text deleted): yours, and a channel's. */
export const goneForGood = (layer: MemoryLayer) => layer === 'person' || layer === 'channel'

/** What the page says a layer is for. */
export function layerAbout(layer: MemoryLayer, name: string, saves?: 'now' | 'suggest' | 'off' | null): string {
  if (layer === 'server') return 'Every agent in every project starts with these. Only admins add or change them; agents and people suggest.'
  if (layer === 'person') return 'How you like to be worked with. Only you see it: not admins, not leads, not the agents\' owners, and nobody else can tell whether it has anything in it. Deleted if you leave.'
  if (layer === 'channel') return name.startsWith('#')
    ? `What agents learned in ${name}, a channel not everyone in its project may see. Only its people see this, and agents start with it only in its threads. Forgetting one deletes it.`
    : `What agents learned in your group message with ${name}. Only its people see this, and agents start with it only there, never in a project. Forgetting one deletes it.`
  return layer === 'project'
    ? `Every agent in ${name} starts with these. Anyone in the project can edit or forget one. ${saves === 'suggest' ? 'Agents\' memories wait for a lead to keep them.' : saves === 'off' ? 'Its leads turned agents\' memories off.' : 'Agents save straight away, with Undo.'}`
    : `Only what whoever answers for ${name} told it: its craft and where it runs. What ${name} learns goes to the project where it learned it, so nothing it learns in one project reaches another.`
}

/** How long a memory lasts, in words: told ones until someone forgets them; learned ones the days of use they have left. */
export function lifeLine(m: Pick<MemoryItem, 'kind' | 'lifetime' | 'daysLeft' | 'relearned'> & { layer?: MemoryLayer }): string {
  if (m.kind === 'told' || m.lifetime == null) return m.layer === 'person' ? 'kept until you forget it' : 'kept until someone forgets it'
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

/** The card's first line: "fixer remembered for Checkout app", "fixer remembered for #payments-incident", "fixer remembered for this group
 * message", or "fixer remembered what Sam said for Checkout app". */
export function cardLine(agent: string, m: Pick<MemoryCardMeta, 'kind' | 'ownerName'> & { layer?: MemoryLayer }, toldBy: string | null): string {
  const where = m.layer === 'channel' && !m.ownerName?.startsWith('#') ? 'this group message' : m.ownerName ?? 'the project'
  return m.kind === 'told' ? `${agent} remembered what ${toldBy ?? 'someone'} said for ${where}` : `${agent} remembered for ${where}`
}

/** The tabs of the memory page: yours, projects by name, each private channel or group message you're in that has memories, one for agents
 * (when there are any to see), then Lumen Labs'. */
export function memoryTabs(layers: LayerSummary[]): { key: string; label: string; count: number }[] {
  const yours = layers.filter(l => l.layer === 'person').map(l => ({ key: 'yours', label: 'Yours', count: l.count }))
  const projects = layers.filter(l => l.layer === 'project').map(l => ({ key: `project-${l.ownerId}`, label: l.name, count: l.count }))
  const channels = layers.filter(l => l.layer === 'channel').map(l => ({ key: `channel-${l.ownerId}`, label: l.name, count: l.count }))
  const agents = layers.filter(l => l.layer === 'agent')
  const server = layers.filter(l => l.layer === 'server').map(l => ({ key: 'server', label: l.name, count: l.count }))
  return [...yours, ...projects, ...channels, ...(agents.length ? [{ key: 'agents', label: 'Agents', count: agents.reduce((n, a) => n + a.count, 0) }] : []), ...server]
}

/** What a channel's card says under the memory: why it was kept there and not in the project. */
export const channelCardNote = (ownerName: string | null) => ownerName?.startsWith('#')
  ? `Kept for ${ownerName} only: not everyone in its project may see it, so agents start with this only in its threads.`
  : 'Kept for this group message only: agents start with it only here, never in a project.'

/** Off the record (memory, slice 3): memory off for a thread, or back on. The thread's summary comes back, and every browser hears it changed. */
export const setOffTheRecord = (threadId: number, off: boolean) => put<ThreadSummary>(`/threads/${threadId}/off-the-record`, { off })

/** The banner at the top of a thread off the record: "Sam turned memory off for this thread: …" ("You turned …" for them). */
export function offTheRecordLine(byName: string | null, byYou: boolean): string {
  const who = byYou ? 'You' : (byName ?? 'Someone')
  return `${who} turned memory off for this thread: agents start with what they know, and nothing new is saved from here.`
}

// ---- the knobs (memory, slice 4; step 13 of mockups/cowork/memory.html): the server's for admins, a project's for its leads, an agent's for
// whoever answers for it. Nothing here reads, counts or shows anyone's memories.
export type MemoryMode = 'on' | 'paused' | 'off'
export type Lifetime = 'doubling' | '28' | 'forever'
export interface ServerKnobs { mode: MemoryMode; layersOff: MemoryLayer[]; budget: number; lifetime: Lifetime; canChange: boolean }
export interface ProjectKnobs { projectId: number; name: string; saves: 'now' | 'suggest' | 'off'; edit: 'anyone' | 'leads'; canChange: boolean }
export interface AgentKnobs { agentId: number; handle: string; startsOff: MemoryLayer[]; maySave: boolean; team: boolean; canChange: boolean }
export const loadServerKnobs = () => get<ServerKnobs>('/memory-settings/server')
export const saveServerKnobs = (k: Omit<ServerKnobs, 'canChange'>) => put('/memory-settings/server', k)
export const loadProjectKnobs = (id: number) => get<ProjectKnobs>(`/memory-settings/projects/${id}`)
export const saveProjectKnobs = (id: number, k: Pick<ProjectKnobs, 'saves' | 'edit'>) => put(`/memory-settings/projects/${id}`, k)
export const loadAgentKnobs = (id: number) => get<AgentKnobs>(`/memory-settings/agents/${id}`)
export const saveAgentKnobs = (id: number, k: Pick<AgentKnobs, 'startsOff' | 'maySave'>) => put(`/memory-settings/agents/${id}`, k)

/** The layers as the knobs name them, in the prototype's order. For an agent, a person's own is "Who gave the work". */
export const KNOB_LAYERS: { layer: MemoryLayer; label: string; agentLabel: string }[] = [
  { layer: 'server', label: 'Lumen Labs', agentLabel: 'Lumen Labs' }, { layer: 'project', label: 'Projects', agentLabel: 'Project' },
  { layer: 'channel', label: 'Private channels', agentLabel: 'Private channel' }, { layer: 'agent', label: 'Agents', agentLabel: 'Its own' },
  { layer: 'person', label: 'People', agentLabel: 'Who gave the work' },
]
/** The server's name in place of "Lumen Labs" in a layer's label. */
export const knobLabel = (label: string, serverName: string) => label === 'Lumen Labs' ? serverName : label

/** Turning layers off (or memory off) forgets what's in them: what to ask before saving, or null when nothing is forgotten. */
export function forgetsWhat(was: Pick<ServerKnobs, 'mode' | 'layersOff'>, next: Pick<ServerKnobs, 'mode' | 'layersOff'>, serverName: string): string | null {
  if (next.mode === 'off' && was.mode !== 'off') return 'Every memory in every layer is forgotten, and people\'s and private channels\' texts are deleted. It can\'t be undone.'
  const newly = next.layersOff.filter(l => !was.layersOff.includes(l))
  if (!newly.length) return null
  const names = newly.map(l => knobLabel(KNOB_LAYERS.find(k => k.layer === l)?.label ?? l, serverName))
  return `${names.join(', ')}: every memory there is forgotten${newly.some(l => l === 'person' || l === 'channel') ? ', and its text deleted' : ''}. It can't be undone.`
}

/** A runner from before memory, as Activity says it. */
export interface RunnerToUpdate { agentId: number; handle: string; where: string | null; sandbox: boolean; shortCommit: string | null }
export const runnerToUpdateLine = (r: RunnerToUpdate) => r.sandbox
  ? `${r.handle}'s sandbox image is from before memory, so its harness sessions start without what agents remember. Update the image${r.where ? ` (${r.where})` : ''}.`
  : `${r.handle}'s runner${r.where ? ` on ${r.where}` : ''} is from before memory, so its harness sessions start without what agents remember. Update cowork-runner there.`
