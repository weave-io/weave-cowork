// Library (docs/build/library.md, slice 2; the prototype mockups/cowork/library-catalogue.html, "The librarian's job", option "A role"): a
// project's library, which a lead turns on, and the librarian role in it, held by the built-in librarian unless a lead gives it to another team
// agent enabled in the project. What GET /api/projects/{id}/library answers, and what Project settings › Library says about it. Slice 3: the
// catalogue, as the Library screen reads it.

import { get, post } from './api'

export interface LibraryAgent { id: number; handle: string; displayName: string; builtIn: boolean }

export interface ProjectLibrary {
  on: boolean
  /** the team agent that holds the librarian role; null when nobody does */
  holder: LibraryAgent | null
  /** the role's last holder left (taken out of the project, or removed): the role waits to be given again */
  vacant: { handle: string | null; why: 'removed' | 'left the project' | string } | null
  /** who last turned it on or off or gave the role, and when */
  changedBy: string | null; changedAt: number | null
  /** a lead: only leads change it */
  canChange: boolean
  /** who answers for the librarian */
  leads: string[]
  /** the server's built-in librarian, once an admin has set it up */
  builtIn: LibraryAgent | null
  /** the team agents enabled in the project: who the role can go to */
  candidates: LibraryAgent[]
}

export type LibrarianState = 'holds' | 'vacant' | 'built-in-takes-it' | 'needs-setup'

/** The Librarian row: who holds the role, or why nobody does and what happens next. */
export function librarian(l: ProjectLibrary): { state: LibrarianState; text: string } {
  if (l.holder) return { state: 'holds', text: `@${l.holder.handle}${l.holder.builtIn ? ' (built in)' : ''}` }
  if (l.vacant) return { state: 'vacant', text: `Vacant: @${l.vacant.handle ?? 'its librarian'} ${l.vacant.why === 'removed' ? 'was removed' : 'left the project'}` }
  if (l.builtIn) return { state: 'built-in-takes-it', text: `@${l.builtIn.handle} (built in) takes it when the library is turned on` }
  return { state: 'needs-setup', text: 'An admin sets up the librarian first' }
}

/** The team agents the role can go to instead of whoever holds it. */
export const others = (l: ProjectLibrary): LibraryAgent[] => l.candidates.filter(c => c.id !== l.holder?.id)

/** Turning the library on gives the role to its holder, or to the built-in librarian; with neither, a lead gives the role first. */
export const canTurnOn = (l: ProjectLibrary): boolean => l.on || !!l.holder || !!l.builtIn

/** "Growth's leads: Rosa", "Growth's leads: Rosa and Alex". */
export function answersFor(project: string, leads: string[]): string {
  const names = leads.length < 2 ? leads.join('') : `${leads.slice(0, -1).join(', ')} and ${leads[leads.length - 1]}`
  return names ? `${project}'s leads: ${names}` : `${project}'s leads`
}

// ---- the catalogue (docs/build/library.md, slice 3; the prototype's "The catalogue"): a project's topics, and a topic's cards ----

export interface CatalogueTopic { name: string; cards: number }
export interface CatalogueFact {
  id: string; text: string; holdsFrom: string | null; posts: number[]
  /** nobody has confirmed, corrected or replaced it in six months: possibly out of date */
  flagged: boolean
}
export interface CatalogueCard {
  id: string
  /** what it was written from: a thread, in a channel, by its title */
  source: { kind: 'thread'; threadId: number; channelId: number; channelName: string | null; title: string }
  topics: string[]
  facts: CatalogueFact[]
  /** the agent that drafted it as it resolved its thread */
  draftedBy: { id: number; handle: string; displayName: string } | null
  draftedAt: number
  /** the librarian confirms a draft (slice 4); until then it is unconfirmed */
  confirmed: boolean
  /** the person who last corrected it, and when */
  correctedBy: { id: number; displayName: string } | null
  correctedAt: number | null
  /** the reader may correct it: a person who sees every one of its sources */
  canCorrect: boolean
}

/** A card withdrawn because a source went away (slice 6): what the Library screen's banner says. No fact's words. */
export interface CatalogueWithdrawal {
  cardId: string; threadId: number; channelId: number; channelName: string | null; title: string
  why: 'redacted' | 'deleted' | 'channel deleted' | string
  postId: number | null
  /** how many facts the card had, and how many of them came only from what went away */
  facts: number; factsOnly: number
  at: number
}

export const loadTopics = (projectId: number) =>
  get<{ on: boolean; topics: CatalogueTopic[]; withdrawn: CatalogueWithdrawal[] }>(`/projects/${projectId}/library/topics`)
export const loadCards = (projectId: number, topic: string | null) =>
  get<{ topic: string | null; cards: CatalogueCard[] }>(`/projects/${projectId}/library/cards${topic ? `?topic=${encodeURIComponent(topic)}` : ''}`)

/** Where a project's library opens, on a topic or its first. */
export const libraryPath = (projectId: number, topic?: string | null) => `/p/${projectId}/library${topic ? `?topic=${encodeURIComponent(topic)}` : ''}`

/** /p/:id/library: the project's id; null for any other address. */
export function parseLibraryPath(path: string): number | null {
  const m = /^\/p\/(\d+)\/library\/?$/.exec(path)
  return m ? Number(m[1]) : null
}

/** The topic to show: the one asked for if the project has it (compared without case, as the catalogue compares topics), else the first. */
export function pickTopic(topics: CatalogueTopic[], asked: string | null | undefined): string | null {
  const want = asked?.trim().toLowerCase()
  return topics.find(t => t.name.toLowerCase() === want)?.name ?? topics[0]?.name ?? null
}

const plural = (n: number, one: string, many = `${one}s`) => `${n} ${n === 1 ? one : many}`

/** Under a topic's name: "3 cards from 2 channels". */
export function topicLine(cards: CatalogueCard[]): string {
  const channels = new Set(cards.map(c => c.source.channelId)).size
  return `${plural(cards.length, 'card')} from ${plural(channels, 'channel')}`
}

/** "14 Dec", or "14 Dec 2025" when it isn't this year. */
const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec']        // not the locale's: en-GB says "Sept"
export function day(at: Date, now: Date = new Date()): string {
  const d = at.getDate(), m = MONTHS[at.getMonth()]
  return at.getFullYear() === now.getFullYear() ? `${d} ${m}` : `${d} ${m} ${at.getFullYear()}`
}

/** A fact's date (yyyy-mm-dd), as "from 1 Oct": the day it holds from. */
export function holdsFrom(f: CatalogueFact, now: Date = new Date()): string | null {
  const m = f.holdsFrom ? /^(\d{4})-(\d{2})-(\d{2})$/.exec(f.holdsFrom) : null
  return m ? `from ${day(new Date(Number(m[1]), Number(m[2]) - 1, Number(m[3])), now)}` : null
}

/** Under a card's title: "#pricing · resolved 9 Dec · 1 fact · drafted by fixer as it resolved", and "· corrected by Rosa" once a person has. */
export function cardLine(c: CatalogueCard, now: Date = new Date()): string {
  const by = c.draftedBy ? `drafted by ${c.draftedBy.displayName} as it resolved` : 'drafted as its thread resolved'
  return [c.source.channelName ? `#${c.source.channelName}` : null, `resolved ${day(new Date(c.draftedAt), now)}`, plural(c.facts.length, 'fact'), by,
    c.correctedBy ? `corrected by ${c.correctedBy.displayName}` : null].filter(Boolean).join(' · ')
}

/** "14:12" today, "9 Dec, 14:12" another day. */
function at(t: Date, now: Date): string {
  const hm = `${String(t.getHours()).padStart(2, '0')}:${String(t.getMinutes()).padStart(2, '0')}`
  return t.toDateString() === now.toDateString() ? hm : `${day(t, now)}, ${hm}`
}

/**
 * The withdrawal banner (the prototype's step 10), around the thread's title: "A post in | Team price | was redacted at 14:12, so its card was
 * withdrawn. 1 fact came only from that post and is gone."
 */
export function withdrawnLine(w: CatalogueWithdrawal, now: Date = new Date()): { before: string; title: string; after: string } {
  const when = at(new Date(w.at), now)
  const opening = w.postId !== null && w.postId === w.threadId
  const what = w.why === 'channel deleted' ? { before: 'The channel of', after: `was deleted at ${when}` }
    : opening ? { before: 'The opening post of', after: `was ${w.why} at ${when}` }
    : { before: 'A post in', after: `was ${w.why} at ${when}` }
  const gone = opening || w.postId === null ? (w.facts === 1 ? 'Its fact is gone.' : `All ${w.facts} of its facts are gone.`)
    : w.factsOnly === 0 ? 'None of its facts came only from that post.'
    : w.factsOnly === 1 ? '1 fact came only from that post and is gone.'
    : `${w.factsOnly} facts came only from that post and are gone.`
  return { before: what.before, title: w.title, after: `${what.after}, so its card was withdrawn. ${gone}` }
}

// ---- Correct card (slice 6): a person who sees every source changes a fact's words or date, or takes a fact or a topic off it ----

/** What the Correct form holds for one fact: its words, its date (yyyy-mm-dd or ''), and whether it's being taken off. */
export interface FactEdit { id: string; text: string; holdsFrom: string; remove: boolean }
export interface CardEdit { facts: FactEdit[]; removeTopics: string[] }

/** The Correct form for a card, as it says now. */
export const editOf = (c: CatalogueCard): CardEdit => ({
  facts: c.facts.map(f => ({ id: f.id, text: f.text, holdsFrom: f.holdsFrom ?? '', remove: false })), removeTopics: [],
})

export interface CorrectionBody {
  facts: { factId: string; text?: string; holdsFrom?: string | null; remove?: true }[]
  removeTopics: string[]
}

/** Only what changed: a fact's new words, its new date (null clears it), a fact or a topic taken off. Null when nothing did. */
export function correction(c: CatalogueCard, e: CardEdit): CorrectionBody | null {
  const facts: CorrectionBody['facts'] = []
  for (const f of e.facts) {
    const was = c.facts.find(x => x.id === f.id)
    if (!was) continue
    if (f.remove) { facts.push({ factId: f.id, remove: true }); continue }
    const change: CorrectionBody['facts'][number] = { factId: f.id }
    const text = f.text.trim().replace(/\s+/g, ' ')
    if (text !== was.text) change.text = text
    const date = f.holdsFrom.trim()
    if (date !== (was.holdsFrom ?? '')) change.holdsFrom = date || null
    if (Object.keys(change).length > 1) facts.push(change)
  }
  const removeTopics = e.removeTopics.filter(t => c.topics.some(x => x.toLowerCase() === t.toLowerCase()))
  return facts.length || removeTopics.length ? { facts, removeTopics } : null
}

/** Why the form can't be saved yet, in the words the server would use; null when it can. */
export function correctionProblem(c: CatalogueCard, e: CardEdit): string | null {
  const kept = e.facts.filter(f => !f.remove)
  if (!kept.length) return 'A card keeps at least one fact.'
  if (kept.some(f => !f.text.trim())) return 'A fact needs words. To take it off the card, remove it.'
  if (kept.some(f => f.holdsFrom.trim() && !/^\d{4}-\d{2}-\d{2}$/.test(f.holdsFrom.trim()))) return 'A date is yyyy-mm-dd.'
  if (c.topics.length - e.removeTopics.length < 1) return 'A card keeps at least one topic.'
  return null
}

export const saveCorrection = (projectId: number, cardId: string, body: CorrectionBody) =>
  post<CatalogueCard>(`/projects/${projectId}/library/cards/${encodeURIComponent(cardId)}/corrections`, body)
