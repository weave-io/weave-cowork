import { describe, expect, it } from 'vitest'
import { autoEntry, canvasVersions, dayOf, entryFor, names, namedEntry, timeOf, type CanvasHistoryEntry } from './history'

// Canvas history in the picker: versions named by their time and who changed them, named versions by their number and name, newest first.
// Times are on 15 December 2026, in the browser's own time zone; a time's own formatting is the browser's (timeOf).
const at = (day: number, hour: number, minute: number) => new Date(2026, 11, day, hour, minute).getTime()
const NOW = at(15, 16, 0)
const PEOPLE: Record<number, string> = { 1: 'Alex', 2: 'Rosa', 3: 'Sam', 4: 'researcher' }
const nameOf = (id: number) => PEOPLE[id] ?? 'someone'
const group = (from: number, to: number, start: number, end: number, by: number[]): CanvasHistoryEntry => ({ from, to, start, end, by })

describe('the day a version is under', () => {
  it('is Today for today', () => { expect(dayOf(at(15, 9, 0), NOW)).toBe('Today') })
  it('is Yesterday for yesterday', () => { expect(dayOf(at(14, 23, 59), NOW)).toBe('Yesterday') })
  it('is the date for an older day', () => { expect(dayOf(at(12, 10, 0), NOW)).toBe('Sat 12 Dec') })
})

describe('who changed a version', () => {
  it('is one name alone', () => { expect(names(['Rosa'])).toBe('Rosa') })
  it('is two names with "and"', () => { expect(names(['Rosa', 'Sam'])).toBe('Rosa and Sam') })
  it('is several names with commas and "and"', () => { expect(names(['Rosa', 'Sam', 'researcher'])).toBe('Rosa, Sam and researcher') })
})

describe('a version the server grouped', () => {
  const v = autoEntry(group(5, 9, at(15, 14, 2), at(15, 14, 31), [2, 4]), NOW, nameOf)

  it('is labelled by when it started and ended', () => { expect(v.label).toBe(`${timeOf(at(15, 14, 2))}–${timeOf(at(15, 14, 31))}`) })
  it('says its day and who changed it under its label', () => { expect(v.sub).toBe('Today · Rosa and researcher') })
  it('shows the canvas at its last change', () => { expect(v.version).toBe(9) })
  it('says in a sentence when it was and who changed it', () => {
    expect(v.words).toBe(`today ${timeOf(at(15, 14, 2))}–${timeOf(at(15, 14, 31))}, by Rosa and researcher`)
  })
  it('is quoted as the time it ended', () => { expect(v.quote).toBe(`as it was at ${timeOf(at(15, 14, 31))} today`) })
  it('within one minute is labelled by that one time', () => {
    expect(autoEntry(group(5, 6, at(15, 14, 2), at(15, 14, 2) + 30_000, [2]), NOW, nameOf).label).toBe(timeOf(at(15, 14, 2)))
  })
  it('that only opened the canvas says so', () => {
    expect(autoEntry(group(1, 1, at(14, 16, 10), at(14, 16, 10), [4]), NOW, nameOf).label).toBe(`Opened ${timeOf(at(14, 16, 10))}`)
  })
  it('of a canvas service says the service changed it', () => {
    expect(autoEntry({ ...group(3, 4, at(15, 9, 0), at(15, 9, 5), []), services: ['forge-service'] }, NOW, nameOf).sub).toBe('Today · forge-service')
  })
})

describe('a named version', () => {
  const v = namedEntry({ number: 2, name: 'Ready for review', by: 2, at: at(15, 15, 40), version: 14 }, NOW, nameOf)

  it('is labelled by its number and name', () => { expect(v.label).toBe('v2 · Ready for review') })
  it('is the stream version it was named at', () => { expect(v.version).toBe(14) })
  it('says who named it', () => { expect(v.sub).toBe(`named by Rosa · ${timeOf(at(15, 15, 40))}`) })
})

describe('a canvas\'s versions in the picker', () => {
  const versions = canvasVersions({
    history: [group(12, 13, at(15, 15, 12), at(15, 15, 38), [2, 3]), group(5, 9, at(15, 14, 2), at(15, 14, 31), [2, 4]), group(1, 3, at(14, 16, 10), at(14, 16, 52), [1, 4])],
    named: [{ number: 1, name: 'First draft', by: 1, at: at(14, 17, 5), version: 4 }, { number: 2, name: 'Ready for review', by: 2, at: at(15, 15, 40), version: 14 }],
    latest: 14, nowVersion: 0, now: NOW, nameOf, current: { version: 0, label: 'Now', sub: 'everyone writing' },
  })

  it('start with the canvas now, then everything else newest first', () => {
    expect(versions.map(v => v.version)).toEqual([0, 14, 13, 9, 4, 3])
  })
  it('mark the canvas now as now', () => { expect(versions[0].mark).toBe('now') })
  it('don\'t list the newest group again when it ends at the canvas now', () => {
    const now = canvasVersions({ history: [group(1, 7, at(15, 15, 0), at(15, 15, 20), [2])], latest: 7, nowVersion: 7, now: NOW, nameOf, current: { version: 7, label: 'Now' } })
    expect(now.map(v => v.version)).toEqual([7])
  })
})

describe('the version a link names', () => {
  const versions = canvasVersions({
    history: [group(5, 9, at(15, 14, 2), at(15, 14, 31), [2]), group(1, 3, at(14, 16, 10), at(14, 16, 52), [1])],
    latest: 12, nowVersion: 0, now: NOW, nameOf, current: { version: 0, label: 'Now' },
  })

  it('is the entry it is', () => { expect(entryFor(versions, 9)?.version).toBe(9) })
  it('inside a group is that group', () => { expect(entryFor(versions, 6)?.version).toBe(9) })
})
