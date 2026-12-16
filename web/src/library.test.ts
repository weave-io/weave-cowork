import { describe, expect, it } from 'vitest'
import {
  answersFor, canTurnOn, cardLine, correction, correctionProblem, editOf, refiled, factLine, holdsFrom, librarian, others, parseLibraryPath, pickTopic, queueAction, queueLine,
  queueTitle, roundLine, roundTitle, timeline, topicChangeLine, topicLine, withdrawnLine,
  type CatalogueCard, type CatalogueWithdrawal, type LibraryAgent, type ProjectLibrary, type QueuedSource, type TopicFact,
} from './library'

const theLibrarian: LibraryAgent = { id: 7, handle: 'librarian', displayName: 'Librarian', builtIn: true }
const archivist: LibraryAgent = { id: 9, handle: 'archivist', displayName: 'Archivist', builtIn: false }
const growths = (over: Partial<ProjectLibrary> = {}): ProjectLibrary => ({
  on: false, holder: null, vacant: null, changedBy: null, changedAt: null, canChange: true, leads: ['Rosa'], builtIn: null, candidates: [], ...over,
})

describe('the Librarian row', () => {
  it('names the built-in librarian holding the role as built in', () => {
    expect(librarian(growths({ on: true, holder: theLibrarian, builtIn: theLibrarian }))).toEqual({ state: 'holds', text: '@librarian (built in)' })
  })
  it('names another team agent holding the role by its handle alone', () => {
    expect(librarian(growths({ on: true, holder: archivist })).text).toBe('@archivist')
  })
  it('says the role is vacant when its holder was removed', () => {
    expect(librarian(growths({ on: true, vacant: { handle: 'archivist', why: 'removed' } }))).toEqual({ state: 'vacant', text: 'Vacant: @archivist was removed' })
  })
  it('says the role is vacant when its holder left the project', () => {
    expect(librarian(growths({ on: true, vacant: { handle: 'archivist', why: 'left the project' } })).text).toBe('Vacant: @archivist left the project')
  })
  it('says the built-in librarian takes the role when nobody holds it yet', () => {
    expect(librarian(growths({ builtIn: theLibrarian })).state).toBe('built-in-takes-it')
  })
  it('says an admin sets up the librarian first when the server has none and nobody holds the role', () => {
    expect(librarian(growths())).toEqual({ state: 'needs-setup', text: 'An admin sets up the librarian first' })
  })
})

describe('who the role can go to', () => {
  it('offers the team agents enabled in the project, except the one holding it', () => {
    expect(others(growths({ holder: theLibrarian, candidates: [theLibrarian, archivist] }))).toEqual([archivist])
  })
})

describe('turning the library on', () => {
  it('can be done once the server has a built-in librarian', () => {
    expect(canTurnOn(growths({ builtIn: theLibrarian }))).toBe(true)
  })
  it('can be done when another team agent holds the role', () => {
    expect(canTurnOn(growths({ holder: archivist }))).toBe(true)
  })
  it('waits for a holder when the server has no librarian and nobody holds the role', () => {
    expect(canTurnOn(growths({ candidates: [archivist] }))).toBe(false)
  })
})

describe('who answers for the librarian', () => {
  it('is the project\'s leads, by name', () => {
    expect(answersFor('Growth', ['Rosa', 'Alex'])).toBe("Growth's leads: Rosa and Alex")
  })
})

const now = new Date(2026, 11, 16, 12, 0)
const upgradeCopy = (over: Partial<CatalogueCard> = {}): CatalogueCard => ({
  id: 'card-1a2b3c4d5e', source: { kind: 'thread', threadId: 42, channelId: 3, channelName: 'pricing', title: 'Upgrade screen copy' }, topics: ['Upgrades'],
  facts: [{ id: 'fact-1', text: 'The upgrade button says "Move to Team".', holdsFrom: '2026-12-14', posts: [43], flagged: false }],
  draftedBy: { id: 9, handle: 'fixer', displayName: 'fixer' }, draftedAt: new Date(2026, 11, 9, 15, 0).getTime(), confirmed: false,
  correctedBy: null, correctedAt: null, canCorrect: true, ...over,
})

describe('the catalogue', () => {
  it('opens on the topic asked for, whatever its case', () => {
    expect(pickTopic([{ name: 'Pricing and packaging', cards: 2 }, { name: 'Upgrades', cards: 1 }], 'upgrades')).toBe('Upgrades')
  })
  it('opens on the first topic when the one asked for isn\'t there', () => {
    expect(pickTopic([{ name: 'Pricing and packaging', cards: 2 }], 'Churn')).toBe('Pricing and packaging')
  })
  it('opens on no topic when the library has none yet', () => {
    expect(pickTopic([], 'Upgrades')).toBeNull()
  })
  it('says how many cards a topic has and from how many channels', () => {
    expect(topicLine([upgradeCopy(), upgradeCopy({ id: 'card-2' }), upgradeCopy({ id: 'card-3', source: { ...upgradeCopy().source, channelId: 4 } })])).toBe('3 cards from 2 channels')
  })
  it('says one card from one channel in the singular', () => {
    expect(topicLine([upgradeCopy()])).toBe('1 card from 1 channel')
  })
  it('says where a card came from, when, how many facts and who drafted it', () => {
    expect(cardLine(upgradeCopy(), now)).toBe('#pricing · resolved 9 Dec · 1 fact · drafted by fixer as it resolved')
  })
  it('says the year of a card from another year', () => {
    expect(cardLine(upgradeCopy({ draftedAt: new Date(2025, 5, 14).getTime() }), now)).toContain('resolved 14 Jun 2025')
  })
  it('dates a fact from the day it holds from', () => {
    expect(holdsFrom(upgradeCopy().facts[0], now)).toBe('from 14 Dec')
  })
  it('gives a fact without a day no date', () => {
    expect(holdsFrom({ ...upgradeCopy().facts[0], holdsFrom: null }, now)).toBeNull()
  })
  it('reads a project\'s library from its address', () => {
    expect(parseLibraryPath('/p/12/library')).toBe(12)
  })
  it('reads no library from a project\'s automations', () => {
    expect(parseLibraryPath('/p/12/automations')).toBeNull()
  })
})

describe('a card the librarian filed', () => {
  const filed = (over: Partial<CatalogueCard> = {}) => upgradeCopy({
    how: 'filed', sourceAt: new Date(2026, 8, 3).getTime(), draftedBy: { id: 7, handle: 'librarian', displayName: 'Librarian' }, confirmed: true, ...over,
  })
  it('says when its source finished and who filed it', () => {
    expect(cardLine(filed(), now)).toBe('#pricing · 3 Sep · 1 fact · filed by Librarian')
  })
  it('says how many of its facts were replaced', () => {
    expect(cardLine(filed({ facts: [upgradeCopy().facts[0], { ...upgradeCopy().facts[0], id: 'fact-2', replacedBy: 'fact-9', replacedAt: 0 }] }), now)).toContain('2 facts, 1 replaced')
  })
  it('says a document version is a document', () => {
    expect(cardLine(filed({ source: { ...upgradeCopy().source, kind: 'document', version: 4 } }), now)).toBe('document version 4 · #pricing · 3 Sep · 1 fact · filed by Librarian')
  })
})

const fact = (id: string, over: Partial<TopicFact> = {}): TopicFact => ({
  id, text: `Fact ${id}`, holdsFrom: null, posts: [], replacedAt: null, replaced: [],
  card: { id: 'card-1', confirmed: true, how: 'filed', sourceAt: new Date(2026, 8, 3).getTime(), source: { kind: 'thread', threadId: 42, channelId: 3, channelName: 'pricing', title: 'Packaging v3 sign-off' }, by: 'Librarian' },
  ...over,
})

describe('a topic\'s latest facts', () => {
  it('puts what a fact replaced right below it, struck through', () => {
    const v = { topic: 'Pricing', inForce: [fact('a', { replaced: [fact('old')] }), fact('b')], earlier: [] }
    expect(timeline(v).map(l => [l.fact.id, l.replaced, l.depth])).toEqual([['a', false, 0], ['old', true, 1], ['b', false, 0]])
  })
  it('puts what a replaced fact replaced in turn below it', () => {
    const v = { topic: 'Pricing', inForce: [fact('a', { replaced: [fact('b', { replaced: [fact('c')] })] })], earlier: [] }
    expect(timeline(v).map(l => l.depth)).toEqual([0, 1, 2])
  })
  it('ends with the topic\'s other replaced facts', () => {
    const v = { topic: 'Pricing', inForce: [fact('a')], earlier: [fact('gone', { replacedAt: 1 })] }
    expect(timeline(v).map(l => [l.fact.id, l.replaced])).toEqual([['a', false], ['gone', true]])
  })
  it('says where a fact in force was decided', () => {
    expect(factLine({ fact: fact('a'), replaced: false, depth: 0 }, now)).toBe('from Packaging v3 sign-off · #pricing')
  })
  it('says when a replaced fact was replaced', () => {
    expect(factLine({ fact: fact('old', { replacedAt: new Date(2026, 8, 3).getTime() }), replaced: true, depth: 1 }, now)).toBe('replaced on 3 Sep · from Packaging v3 sign-off · #pricing')
  })
  it('says a fact from a draft nobody confirmed is unconfirmed', () => {
    expect(factLine({ fact: fact('a', { card: { ...fact('a').card, confirmed: false } }), replaced: false, depth: 0 }, now)).toBe('from Packaging v3 sign-off · #pricing · unconfirmed')
  })
})

const queued = (over: Partial<QueuedSource> = {}): QueuedSource => ({
  source: 'thread-42', kind: 'thread', title: 'Packaging v3 sign-off', name: null, version: 0, channelId: 3, channelName: 'pricing', threadId: 42,
  how: 'archived', finishedBy: 'Rosa', finishedAt: new Date(2026, 11, 16, 10).getTime(), cardId: null, draftedBy: null, ...over,
})

describe('the Filing tab', () => {
  it('asks the librarian to file a source nobody drafted', () => {
    expect(queueAction(queued())).toBe('to file')
  })
  it('asks the librarian to confirm a draft', () => {
    expect(queueAction(queued({ cardId: 'card-1', draftedBy: 'fixer' }))).toBe('to confirm')
  })
  it('says who finished a source and when', () => {
    expect(queueLine(queued(), now)).toBe('#pricing · archived by Rosa on 16 Dec')
  })
  it('says which agent drafted a card that waits', () => {
    expect(queueLine(queued({ how: 'resolved', cardId: 'card-1', draftedBy: 'fixer' }), now)).toBe('#pricing · drafted by fixer as it resolved on 16 Dec')
  })
  it('names a document by its version and its name', () => {
    expect(queueTitle(queued({ kind: 'document', title: 'Pricing v3', version: 4, name: 'Final' }))).toBe('Pricing v3 · version 4 “Final”')
  })
  it('says a topic was merged into another', () => {
    expect(topicChangeLine({ kind: 'merged', topics: ['Pricing', 'Prices'], into: 'Pricing and packaging', by: 'Librarian', at: 0 })).toBe('Merged Pricing and Prices into Pricing and packaging')
  })
  it('says a topic was renamed', () => {
    expect(topicChangeLine({ kind: 'renamed', topics: ['Upsell'], into: 'Upgrades', by: 'Librarian', at: 0 })).toBe('Renamed Upsell to Upgrades')
  })
})

describe('a filing round', () => {
  const round = { threadId: 91, channelId: 7, channelName: 'growth-library', audience: 'public', sources: 3, handled: 2, startedAt: new Date(2026, 11, 16, 15, 0).getTime(), endedAt: null }
  it('names the public channels it files for', () => {
    expect(roundTitle(round, 'Growth')).toBe("Growth's public channels")
  })
  it('names the private channel it files', () => {
    expect(roundTitle({ ...round, audience: 'channel', channelName: 'upgrades' }, 'Growth')).toBe('#upgrades')
  })
  it('says when it started, how much of it is handled and that it is going', () => {
    expect(roundLine(round, now)).toBe('16 Dec, 15:00 · 2 of 3 handled · going')
  })
  it('says a round whose turn ended is done', () => {
    expect(roundLine({ ...round, handled: 3, endedAt: 1 }, now)).toBe('16 Dec, 15:00 · 3 of 3 handled · done')
  })
})

describe('a corrected card', () => {
  it('says who corrected it', () => {
    expect(cardLine(upgradeCopy({ correctedBy: { id: 2, displayName: 'Rosa' } }), now)).toBe('#pricing · resolved 9 Dec · 1 fact · drafted by fixer as it resolved · corrected by Rosa')
  })
})

const teamPrice = (over: Partial<CatalogueWithdrawal> = {}): CatalogueWithdrawal => ({
  cardId: 'card-77', threadId: 4180, channelId: 3, channelName: 'pricing', title: 'Packaging v3 sign-off', why: 'redacted', postId: 4185, facts: 3, factsOnly: 1,
  at: new Date(2026, 11, 16, 14, 12).getTime(), ...over,
})

describe('the withdrawal banner', () => {
  it('says a post in the thread was redacted, when, and that the fact from it is gone', () => {
    expect(withdrawnLine(teamPrice(), new Date(2026, 11, 16, 15, 0))).toEqual({
      before: 'A post in', title: 'Packaging v3 sign-off', after: 'was redacted at 14:12, so its card was withdrawn. 1 fact came only from that post and is gone.',
    })
  })
  it('counts the facts that came only from the post in the plural', () => {
    expect(withdrawnLine(teamPrice({ factsOnly: 2 }), now).after).toContain('2 facts came only from that post and are gone.')
  })
  it('says when no fact came only from the post', () => {
    expect(withdrawnLine(teamPrice({ factsOnly: 0 }), now).after).toContain('None of its facts came only from that post.')
  })
  it('names the day of a withdrawal on another day', () => {
    expect(withdrawnLine(teamPrice({ at: new Date(2026, 11, 14, 9, 5).getTime() }), now).after).toMatch(/^was redacted at 14 Dec, 09:05,/)
  })
  it('says the opening post went and took every fact with it', () => {
    expect(withdrawnLine(teamPrice({ why: 'deleted', postId: 4180 }), new Date(2026, 11, 16, 15, 0))).toEqual({
      before: 'The opening post of', title: 'Packaging v3 sign-off', after: 'was deleted at 14:12, so its card was withdrawn. All 3 of its facts are gone.',
    })
  })
})

describe('correcting a card', () => {
  it('sends nothing when nothing changed', () => {
    expect(correction(upgradeCopy(), editOf(upgradeCopy()))).toBeNull()
  })
  it('sends a fact\'s new words alone, its spaces collapsed', () => {
    const e = editOf(upgradeCopy()); e.facts[0].text = '  The upgrade button says   "Go Team".'
    expect(correction(upgradeCopy(), e)).toEqual({ facts: [{ factId: 'fact-1', text: 'The upgrade button says "Go Team".' }], removeTopics: [] })
  })
  it('clears a fact\'s date with null', () => {
    const e = editOf(upgradeCopy()); e.facts[0].holdsFrom = ''
    expect(correction(upgradeCopy(), e)).toEqual({ facts: [{ factId: 'fact-1', holdsFrom: null }], removeTopics: [] })
  })
  it('takes a fact off without its words', () => {
    const e = editOf(upgradeCopy()); e.facts[0].text = 'changed'; e.facts[0].remove = true
    expect(correction(upgradeCopy(), e)).toEqual({ facts: [{ factId: 'fact-1', remove: true }], removeTopics: [] })
  })
  it('takes a topic off', () => {
    const card = upgradeCopy({ topics: ['Upgrades', 'Pricing'] }); const e = { ...editOf(card), removeTopics: ['pricing'] }
    expect(correction(card, e)).toEqual({ facts: [], removeTopics: ['pricing'] })
  })
  it('won\'t take a card\'s last fact off', () => {
    const e = editOf(upgradeCopy()); e.facts[0].remove = true
    expect(correctionProblem(upgradeCopy(), e)).toBe('A card keeps at least one fact.')
  })
  it('won\'t take a card\'s last topic off', () => {
    expect(correctionProblem(upgradeCopy(), { ...editOf(upgradeCopy()), removeTopics: ['Upgrades'] })).toBe('A card keeps at least one topic.')
  })
  it('won\'t keep a fact without words', () => {
    const e = editOf(upgradeCopy()); e.facts[0].text = '   '
    expect(correctionProblem(upgradeCopy(), e)).toBe('A fact needs words. To take it off the card, remove it.')
  })
})

describe('a withdrawn card filed again', () => {
  const w = { cardId: 'card-77', threadId: 4180, channelId: 3, channelName: 'pricing', title: 'Packaging v3 sign-off', why: 'redacted', postId: 4185, facts: 3, factsOnly: 1,
    at: new Date(2026, 11, 16, 14, 12).getTime() }
  it('says when it was refiled', () => {
    expect(refiled({ ...w, refiledAt: new Date(2026, 11, 16, 14, 13).getTime() }, new Date(2026, 11, 16, 15, 0))).toBe('refiled 14:13')
  })
  it('says nothing while it waits to be filed again', () => {
    expect(refiled(w, new Date(2026, 11, 16, 15, 0))).toBeNull()
  })
  it('says an artifact filed from the thread was redacted', () => {
    expect(withdrawnLine({ ...w, why: 'artifact redacted', postId: null, facts: 2 }, new Date(2026, 11, 16, 15, 0)).before).toBe('An artifact filed from')
  })
})
