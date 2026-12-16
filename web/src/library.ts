// Library (docs/build/library.md, slice 2; the prototype mockups/cowork/library-catalogue.html, "The librarian's job", option "A role"): a
// project's library, which a lead turns on, and the librarian role in it, held by the built-in librarian unless a lead gives it to another team
// agent enabled in the project. What GET /api/projects/{id}/library answers, and what Project settings › Library says about it. Slice 3: the
// catalogue, as the Library screen reads it.

import { get } from './api'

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
export interface CatalogueFact { id: string; text: string; holdsFrom: string | null; posts: number[] }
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
}

export const loadTopics = (projectId: number) => get<{ on: boolean; topics: CatalogueTopic[] }>(`/projects/${projectId}/library/topics`)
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

/** Under a card's title: "#pricing · resolved 9 Dec · 1 fact · drafted by fixer as it resolved". */
export function cardLine(c: CatalogueCard, now: Date = new Date()): string {
  const by = c.draftedBy ? `drafted by ${c.draftedBy.displayName} as it resolved` : 'drafted as its thread resolved'
  return [c.source.channelName ? `#${c.source.channelName}` : null, `resolved ${day(new Date(c.draftedAt), now)}`, plural(c.facts.length, 'fact'), by].filter(Boolean).join(' · ')
}
