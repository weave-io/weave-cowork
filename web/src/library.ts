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
  /** the fact that replaced it (slice 4), and when that fact was decided */
  replacedBy?: string | null; replacedAt?: number | null
}
/** What a card was written from: a thread, a document's named version or an artifact's version, in a thread and a channel, by its title. */
export interface CatalogueSource { kind: 'thread' | 'document' | 'artifact'; threadId: number; channelId: number; channelName: string | null; title: string; version?: number | null }
export interface CatalogueCard {
  id: string
  source: CatalogueSource
  topics: string[]
  facts: CatalogueFact[]
  /** the agent that drafted it as it resolved its thread, or the librarian that filed it */
  draftedBy: { id: number; handle: string; displayName: string } | null
  draftedAt: number
  /** drafted by an agent as it resolved its thread, or filed by the librarian (slice 4) */
  how?: 'drafted' | 'filed'
  /** when its source finished: resolved, archived, named, published */
  sourceAt?: number
  /** the librarian confirms a draft; a card it filed is confirmed */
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
  /** when its thread was filed again since, if it was */
  refiledAt?: number | null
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
export function holdsFrom(f: Pick<CatalogueFact, 'holdsFrom'>, now: Date = new Date()): string | null {
  const m = f.holdsFrom ? /^(\d{4})-(\d{2})-(\d{2})$/.exec(f.holdsFrom) : null
  return m ? `from ${day(new Date(Number(m[1]), Number(m[2]) - 1, Number(m[3])), now)}` : null
}

/** How many facts a card has, and how many of them were replaced: "3 facts, 2 replaced". */
function factCount(c: CatalogueCard): string {
  const replaced = c.facts.filter(f => f.replacedBy).length
  return replaced ? `${plural(c.facts.length, 'fact')}, ${replaced} replaced` : plural(c.facts.length, 'fact')
}

/** What a source is, before its channel: "document version 4", "artifact v2"; nothing for a thread. */
function sourceKind(s: CatalogueSource): string | null {
  if (s.kind === 'document') return s.version ? `document version ${s.version}` : 'document'
  if (s.kind === 'artifact') return s.version ? `artifact v${s.version}` : 'artifact'
  return null
}

/** Under a card's title: "#pricing · resolved 9 Dec · 1 fact · drafted by fixer as it resolved", or for a card the librarian filed
 *  "#pricing · 3 Sep · 3 facts, 2 replaced · filed by Librarian"; and "· corrected by Rosa" once a person has. */
export function cardLine(c: CatalogueCard, now: Date = new Date()): string {
  const channel = c.source.channelName ? `#${c.source.channelName}` : null
  const corrected = c.correctedBy ? `corrected by ${c.correctedBy.displayName}` : null
  if (c.how === 'filed') {
    const by = c.draftedBy ? `filed by ${c.draftedBy.displayName}` : 'filed by the librarian'
    return [sourceKind(c.source), channel, day(new Date(c.sourceAt ?? c.draftedAt), now), factCount(c), by, corrected].filter(Boolean).join(' · ')
  }
  const by = c.draftedBy ? `drafted by ${c.draftedBy.displayName} as it resolved` : 'drafted as its thread resolved'
  return [channel, `resolved ${day(new Date(c.draftedAt), now)}`, factCount(c), by, corrected].filter(Boolean).join(' · ')
}

/** A card's kind as its icon says it: T, D, A. */
export const kindLetter = (s: CatalogueSource): string => (s.kind === 'document' ? 'D' : s.kind === 'artifact' ? 'A' : 'T')

// ---- a topic's facts (slices 4 and 5; the prototype's "Latest, newest first"): in force, newest first, and what each replaced below it ----

export interface TopicFact {
  id: string; text: string; holdsFrom: string | null; posts: number[]
  /** nobody has confirmed, corrected or replaced it in six months */
  flagged?: boolean
  /** when what replaced it was decided; null while it's in force */
  replacedAt: number | null
  card: { id: string; confirmed: boolean; how: 'drafted' | 'filed'; sourceAt: number; source: CatalogueSource; by: string | null }
  /** the facts it replaced, newest first */
  replaced: TopicFact[]
}
export interface TopicFactsView { topic: string; inForce: TopicFact[]; earlier: TopicFact[] }

export const loadTopicFacts = (projectId: number, topic: string) => get<TopicFactsView>(`/projects/${projectId}/library/facts?topic=${encodeURIComponent(topic)}`)

/** One line of the timeline: a fact, and whether it's in force or was replaced (then shown struck through, under what replaced it). */
export interface TimelineLine { fact: TopicFact; replaced: boolean; depth: number }

/** The timeline, as the topic page draws it: each fact in force, newest first, with what it replaced right below it; then the topic's other
 *  replaced facts. */
export function timeline(v: TopicFactsView): TimelineLine[] {
  const lines: TimelineLine[] = []
  const under = (f: TopicFact, depth: number) => { for (const r of f.replaced) { lines.push({ fact: r, replaced: true, depth }); under(r, depth + 1) } }
  for (const f of v.inForce) { lines.push({ fact: f, replaced: false, depth: 0 }); under(f, 1) }
  for (const f of v.earlier) lines.push({ fact: f, replaced: true, depth: 0 })
  return lines
}

/** Under a fact on the timeline: where it was decided, and for a replaced one, when it was replaced.
 *  "from Packaging v3 sign-off · #pricing", "replaced on 3 Sep · from Packaging for launch · #pricing · unconfirmed". */
export function factLine(l: TimelineLine, now: Date = new Date()): string {
  const s = l.fact.card.source
  const from = `from ${s.title}${s.kind === 'document' && s.version ? `, version ${s.version}` : s.kind === 'artifact' && s.version ? ` v${s.version}` : ''}`
  return [l.replaced && l.fact.replacedAt ? `replaced on ${day(new Date(l.fact.replacedAt), now)}` : l.replaced ? 'replaced' : null, from,
    s.channelName ? `#${s.channelName}` : null, l.fact.card.confirmed ? null : 'unconfirmed'].filter(Boolean).join(' · ')
}

// ---- the Filing tab (slices 4 and 5): what waits in the queue, and the topic changes leads see ----

export interface QueuedSource {
  /** how the librarian's tools name it: thread-42, document-7-v4, artifact-9-v2 */
  source: string
  kind: 'thread' | 'document' | 'artifact'
  title: string; name: string | null; version: number
  channelId: number; channelName: string | null; threadId: number
  how: 'resolved' | 'archived' | 'named' | 'published' | string
  finishedBy: string | null; finishedAt: number
  /** a card an agent drafted of it, which waits to be confirmed */
  cardId: string | null; draftedBy: string | null
}
export interface TopicChange { kind: 'added' | 'renamed' | 'merged' | string; topics: string[]; into: string | null; by: string | null; at: number }
/** A filing round: its thread (in the project's library channel for its public channels, or in the private channel it files), how many sources it
 *  started with and how many of them are filed, confirmed or skipped now, and whether it's still going. */
export interface FilingRound {
  threadId: number; channelId: number; channelName: string
  audience: 'public' | 'channel' | string
  sources: number; handled: number
  startedAt: number; endedAt: number | null
}
export interface FilingView {
  on: boolean
  /** who holds the librarian role, by name */
  librarian: string | null
  waiting: QueuedSource[]
  /** the rounds this person may see, newest first */
  rounds?: FilingRound[]
  /** for the project's leads only; null for anyone else */
  topicChanges: TopicChange[] | null
}

export const loadFiling = (projectId: number) => get<FilingView>(`/projects/${projectId}/library/filing`)

/** What a waiting line asks of the librarian: confirm a draft, or file the source. */
export const queueAction = (q: QueuedSource): 'to confirm' | 'to file' => (q.cardId ? 'to confirm' : 'to file')

/** A waiting line's title: the thread's, or "Pricing v3 · version 4 “Final”", "Report v2". */
export function queueTitle(q: QueuedSource): string {
  if (q.kind === 'document') return `${q.title} · version ${q.version}${q.name ? ` “${q.name}”` : ''}`
  if (q.kind === 'artifact') return `${q.title} v${q.version}`
  return q.title
}

/** Under a waiting line: "#pricing · archived by Rosa on 16 Dec", "#upgrades · drafted by fixer as it resolved on 16 Dec". */
export function queueLine(q: QueuedSource, now: Date = new Date()): string {
  const when = day(new Date(q.finishedAt), now)
  const what = q.cardId
    ? `drafted by ${q.draftedBy ?? 'an agent'} as it resolved on ${when}`
    : `${q.how}${q.finishedBy ? ` by ${q.finishedBy}` : ''} on ${when}`
  return [q.kind === 'document' ? 'document' : q.kind === 'artifact' ? 'artifact' : null, q.channelName ? `#${q.channelName}` : null, what].filter(Boolean).join(' · ')
}

/** A topic change, as leads read it: "Added Trials", "Renamed Upsell to Upgrades", "Merged Pricing and Prices into Pricing and packaging". */
export function topicChangeLine(t: TopicChange): string {
  const names = t.topics.length < 2 ? t.topics.join('') : `${t.topics.slice(0, -1).join(', ')} and ${t.topics[t.topics.length - 1]}`
  if (t.kind === 'renamed') return `Renamed ${names} to ${t.into}`
  if (t.kind === 'merged') return `Merged ${names} into ${t.into}`
  return `Added ${names}`
}

/** "16 Dec, 15:00": when a round started. */
export function roundAt(ms: number, now: Date = new Date()): string {
  const d = new Date(ms)
  return `${day(d, now)}, ${String(d.getHours()).padStart(2, '0')}:${String(d.getMinutes()).padStart(2, '0')}`
}

/** A round's title: "The project's public channels", "#upgrades". */
export const roundTitle = (r: FilingRound, project: string): string => (r.audience === 'public' ? `${project}'s public channels` : `#${r.channelName}`)

/** Under a round: "16 Dec, 15:00 · 2 of 3 handled · going", "… · 3 of 3 handled · done". */
export function roundLine(r: FilingRound, now: Date = new Date()): string {
  return [roundAt(r.startedAt, now), `${r.handled} of ${r.sources} handled`, r.endedAt == null ? 'going' : 'done'].join(' · ')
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
    : w.why === 'artifact redacted' ? { before: 'An artifact filed from', after: `was redacted at ${when}` }
    : opening ? { before: 'The opening post of', after: `was ${w.why} at ${when}` }
    : { before: 'A post in', after: `was ${w.why} at ${when}` }
  const gone = opening || w.postId === null ? (w.facts === 1 ? 'Its fact is gone.' : `All ${w.facts} of its facts are gone.`)
    : w.factsOnly === 0 ? 'None of its facts came only from that post.'
    : w.factsOnly === 1 ? '1 fact came only from that post and is gone.'
    : `${w.factsOnly} facts came only from that post and are gone.`
  return { before: what.before, title: w.title, after: `${what.after}, so its card was withdrawn. ${gone}` }
}

/** The banner's pill once the thread was filed again: "refiled 14:13". */
export const refiled = (w: CatalogueWithdrawal, now: Date = new Date()): string | null => (w.refiledAt ? `refiled ${at(new Date(w.refiledAt), now)}` : null)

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
