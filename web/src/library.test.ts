import { describe, expect, it } from 'vitest'
import { answersFor, canTurnOn, librarian, others, type LibraryAgent, type ProjectLibrary } from './library'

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
