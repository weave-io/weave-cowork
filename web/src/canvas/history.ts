// A canvas's versions as people pick them (Canvas history, mockups/cowork/canvas-versions.html). The server groups a canvas's changes into a
// version until nobody has changed it for 5 minutes, or for at most 30 minutes of steady work (GET /api/canvases/{id}: history). Such a version
// has no number: it's named by its time and who changed it ("14:02–14:31 · Rosa and researcher"). A document's named versions keep their number
// and name ("v2 · Ready for review"), at the stream version they were named at. Every entry's value is a stream version of the canvas, the one
// a link or a quote names. Pure, so the rules are testable.

/** One version of a canvas from the server: the stream versions it spans (picking it shows `to`), when, and who changed it. */
export interface CanvasHistoryEntry { from: number; to: number; start: number; end: number; by: number[]; services?: string[] }
/** A document's named version, at the stream version it was named at. */
export interface NamedAt { number: number; name: string; by: number; at: number; version: number }

/** One entry in the version picker. `words` say it in a sentence ("today 14:02–14:31, by Rosa and researcher"); `quote` is how a reply
 *  quoting it says it ("as it was at 14:31 today"). */
export interface VersionEntry {
  version: number
  label: string
  sub?: string
  mark?: 'now' | 'named' | 'auto' | 'plain'
  by?: number[]
  /** the day it's under in the picker ("Today", "Yesterday", "Mon 14 Dec") */
  day?: string
  words?: string
  quote?: string
}

const DAY = 24 * 60 * 60 * 1000
const midnight = (ms: number) => { const d = new Date(ms); d.setHours(0, 0, 0, 0); return d.getTime() }

/** The day a time is on, as the picker heads it: "Today", "Yesterday", or "Mon 14 Dec". */
export function dayOf(ms: number, now: number): string {
  const days = Math.round((midnight(now) - midnight(ms)) / DAY)
  if (days === 0) return 'Today'
  if (days === 1) return 'Yesterday'
  return new Date(ms).toLocaleDateString('en-GB', { weekday: 'short', day: 'numeric', month: 'short' })
}
export const timeOf = (ms: number) => new Date(ms).toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' })
/** A day inside a sentence: "today", "yesterday", "on Mon 14 Dec". */
const dayInWords = (ms: number, now: number) => { const d = dayOf(ms, now); return d === 'Today' || d === 'Yesterday' ? d.toLowerCase() : `on ${d}` }

/** "Rosa", "Rosa and Sam", "Rosa, Sam and researcher". */
export function names(list: string[]): string {
  if (list.length <= 1) return list[0] ?? 'someone'
  return `${list.slice(0, -1).join(', ')} and ${list[list.length - 1]}`
}

/** A version the server grouped, as the picker shows it. */
export function autoEntry(h: CanvasHistoryEntry, now: number, nameOf: (id: number) => string): VersionEntry {
  const who = names([...h.by.map(nameOf), ...(h.services ?? [])])
  const opened = h.from === 1 && h.start === h.end
  // within one minute it's one time, not "12:35–12:35"
  const moment = timeOf(h.start) === timeOf(h.end)
  const when = opened ? `Opened ${timeOf(h.start)}` : moment ? timeOf(h.start) : `${timeOf(h.start)}–${timeOf(h.end)}`
  const day = dayOf(h.end, now)
  const span = opened ? `as it opened at ${timeOf(h.start)}` : moment ? `at ${timeOf(h.start)}` : `${timeOf(h.start)}–${timeOf(h.end)}`
  return {
    version: h.to, label: when, sub: `${day} · ${who}`, mark: 'auto', by: h.by, day,
    words: `${dayInWords(h.end, now)} ${span}, by ${who}`,
    quote: `as it was at ${timeOf(h.end)} ${dayInWords(h.end, now)}`,
  }
}

/** A document's named version, as the picker shows it. */
export function namedEntry(n: NamedAt, now: number, nameOf: (id: number) => string): VersionEntry {
  return {
    version: n.version, label: `v${n.number} · ${n.name}`, sub: `named by ${nameOf(n.by)} · ${timeOf(n.at)}`, mark: 'named', by: [n.by],
    day: dayOf(n.at, now), words: `v${n.number}, “${n.name}”`, quote: `v${n.number}, “${n.name}”`,
  }
}

/** A canvas's versions for the picker, newest first: `current` (the canvas now, whose value is `nowVersion`), then its named versions and the
 *  versions the server grouped, by version. The newest group, when it ends at the canvas's latest version, is the canvas now: it isn't listed
 *  twice. */
export function canvasVersions(opts: {
  history: CanvasHistoryEntry[]; named?: NamedAt[]; latest: number; nowVersion: number; current: VersionEntry; now: number; nameOf: (id: number) => string
}): VersionEntry[] {
  const { history, named = [], latest, now, nameOf } = opts
  const earlier = [
    ...named.filter(n => n.version > 0).map(n => namedEntry(n, now, nameOf)),
    ...history.filter(h => h.to !== latest).map(h => autoEntry(h, now, nameOf)),
  ].sort((a, b) => b.version - a.version)
  return [{ ...opts.current, version: opts.nowVersion, mark: 'now' }, ...earlier]
}

/** The entry a version is, for the read-only banner and the quote: the picked entry, or (a link to a version inside a group) the group's. */
export function entryFor(entries: VersionEntry[], version: number): VersionEntry | null {
  const exact = entries.find(e => e.version === version)
  if (exact) return exact
  // the smallest version at or after it: the version that version is part of
  return [...entries].filter(e => e.mark === 'auto' && e.version >= version).sort((a, b) => a.version - b.version)[0] ?? null
}
