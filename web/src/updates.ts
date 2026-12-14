// Updates (Hosting, ideas/version-and-updates): which version of CoWork the server runs and what its updater has done, for admins. Every line
// here is something the updater told the server; the server never updates itself. The words follow mockups/cowork/updates.html.
import { formatDateTime, formatDuration, formatRelative, type LocaleOptions } from '@/lib/format'
import { versionLabel, type ServerVersion } from './version'

export interface UpdateEntry {
  from: string | null; to: string | null
  /** null while it runs; "unfinished" when a newer one started before it said how it ended */
  outcome: 'updated' | 'failed' | 'unfinished' | null
  step: string | null; output: string | null; wentBack: boolean; healthy: boolean | null
  startedAt: number | null; endedAt: number | null
  /** seconds */
  took: number | null
}

export type UpdatesState =
  | { kind: 'none' }
  | { kind: 'up-to-date' }
  | { kind: 'behind'; behind: number; passed: number; newest: string | null }
  | { kind: 'off'; behind: number | null; passed: number | null }
  /** `number` of `of` when the updater numbers its steps; `stepAt` is when it reached the step it's on */
  | { kind: 'updating'; to: string | null; step: string | null; number?: number | null; of?: number | null; stepAt?: number | null; startedAt: number | null }
  | { kind: 'failing'; since: number | null; tries: number; last: UpdateEntry | null }

export interface Updater {
  name: string; machine: string | null; follows: string | null; everyMinutes: number | null; automatic: boolean
  turnOnCommand: string | null; logsCommand: string | null
}

/** GET /api/hosting/updates */
export interface UpdatesView {
  version: ServerVersion; runningSince: number | null; updater: Updater | null; lastReport: number | null
  state: UpdatesState; recent: UpdateEntry[]; earlier: number
}

/** Update trouble (the bootstrap's `updates`, admins only): the bar across the app and the dot on the server menu. */
export interface UpdateTrouble { since: number | null; tries: number; stillOn: ServerVersion }

export const short = (commit: string | null | undefined) => commit ? commit.slice(0, 7) : 'an unknown version'
const plural = (n: number, one: string, many: string) => `${n} ${n === 1 ? one : many}`
export const tries = (n: number) => plural(n, 'try', 'tries')
/** "Building the sandbox image" → "building the sandbox image", to sit inside a sentence. */
export const inSentence = (step: string) => step.charAt(0).toLowerCase() + step.slice(1)

/** The bar's line: "Updates have failed since 13 Dec, 09:10", then "still on 13 Dec 2026 (61e3f08) · 14 tries". */
/** `where` pins the locale and time zone (tests); leave it out for the reader's own. */
export function troubleLine(t: UpdateTrouble, now = Date.now(), where: LocaleOptions = {}): { title: string; rest: string } {
  const v = t.stillOn
  const stillOn = !v.shortCommit ? 'still on the build it had' : `still on ${v.date != null ? `${versionLabel(v)!.split(' · ')[0]} (${v.shortCommit})` : v.shortCommit}`
  return { title: t.since != null ? `Updates have failed since ${formatDateTime(t.since, { now, ...where })}` : 'Updates are failing', rest: `${stillOn} · ${tries(t.tries)}` }
}

/** The state's headline and the line under it. */
export function stateText(v: UpdatesView, now = Date.now(), where: LocaleOptions = {}): { title: string; detail: string } {
  const s = v.state, checked = v.lastReport != null ? `checked ${formatRelative(v.lastReport, { now, ...where })}` : ''
  const follows = v.updater?.follows ?? 'main'
  const join = (...parts: string[]) => parts.filter(Boolean).join(' · ')
  switch (s.kind) {
    case 'none':
      return { title: 'No updater reports to this server', detail: 'Updating it is up to whatever runs it: a container is started from a newer image. An updater that reports here shows what it does in this window.' }
    case 'up-to-date':
      return { title: 'Up to date', detail: join(`Nothing newer on ${follows}`, checked) }
    case 'behind': {
      const when = v.updater?.everyMinutes ? `within ${plural(v.updater.everyMinutes, 'minute', 'minutes')}` : 'on its next run'
      const passed = s.passed === 0 ? 'None has passed its checks yet' : `${s.passed} passed ${s.passed === 1 ? 'its' : 'their'} checks`
      const next = s.newest && s.passed > 0 && v.updater?.automatic !== false ? `. Updating to ${short(s.newest)} ${when}` : ''
      return { title: `${plural(s.behind, 'commit', 'commits')} behind ${follows}`, detail: join(passed + next, checked) }
    }
    case 'off': {
      const behind = s.behind == null ? '' : s.behind === 0 ? 'up to date' : `${plural(s.behind, 'commit', 'commits')} behind ${follows}`
      const passed = s.behind && s.passed != null ? `${s.passed} of them passed their checks. ` : ''
      const where = v.updater?.machine ? `, on ${v.updater.machine}` : ''
      return { title: join('Automatic updates are off', behind), detail: v.updater?.turnOnCommand ? `${passed}To update now, or to turn automatic updates on${where}, run:` : passed.trim() }
    }
    case 'updating': {
      // "Building the server and the runner (step 2 of 5) · started 1 minute ago · updating for 6 min": the step, since when, and the whole update
      const step = s.step ? `${s.step}${s.number != null && s.of != null ? ` (step ${s.number} of ${s.of})` : ''}` : 'Updating'
      const stepAt = s.stepAt ?? s.startedAt
      const longer = s.startedAt != null && stepAt != null && stepAt - s.startedAt >= 60_000 ? `updating for ${formatDuration(now - s.startedAt, { precision: 'minutes' })}` : ''
      return {
        title: `Updating to ${short(s.to)}`,
        detail: join(step, stepAt != null ? `started ${formatRelative(stepAt, { now, ...where })}` : '', longer) + '. The server restarts at the end; the app reconnects by itself.',
      }
    }
    case 'failing': {
      const last = s.last
      const on = short(v.version.commit)
      const lastTry = last ? ` The last try, to ${short(last.to)}${last.endedAt != null ? ` at ${formatDateTime(last.endedAt, { now, ...where })}` : ''}, failed${last.step ? ` while ${inSentence(last.step)}` : ''}${last.output ? ':' : '.'}` : ''
      return {
        title: join(s.since != null ? `Updates have failed since ${formatDateTime(s.since, { now, ...where })}` : 'Updates are failing', tries(s.tries)),
        detail: `Still on ${on}${last?.healthy ? ', which is healthy' : ''}.${lastTry}`,
      }
    }
  }
}

/** What happened after a failed try, and where to look. */
export function afterFailure(last: UpdateEntry | null, updater: Updater | null): string {
  const back = !last ? '' : last.wentBack ? 'It went back to the build and the database it had. ' : 'The server kept running, untouched. '
  const where = updater?.logsCommand ? ` ${updater.machine ? `On ${updater.machine}, the` : 'The'} whole log:` : ''
  return `${back}It tries again when ${updater?.follows ?? 'main'} has a newer commit.${where}`
}

/** A line of Recent updates: what it did, and why or how long it took. */
export function historyText(u: UpdateEntry): { icon: 'ok' | 'bad' | 'back' | 'open'; title: string; why: string } {
  switch (u.outcome) {
    case 'updated':
      return { icon: 'ok', title: `Updated from ${short(u.from)} to ${short(u.to)}`, why: u.took != null ? `Took ${formatDuration(u.took * 1000, { precision: 'minutes' })}` : '' }
    case 'failed': {
      const why = [u.step ? `${u.step} failed.` : 'It failed.', u.wentBack ? 'The build and the database it had are back.' : '', u.healthy === false ? 'The server wasn’t healthy afterwards.' : '']
      return u.wentBack
        ? { icon: 'back', title: `Couldn’t update to ${short(u.to)}; went back to ${short(u.from)}`, why: why.filter(Boolean).join(' ') }
        : { icon: 'bad', title: `Couldn’t update to ${short(u.to)}; still on ${short(u.from)}`, why: why.filter(Boolean).join(' ') }
    }
    case 'unfinished':
      return { icon: 'open', title: `Started updating to ${short(u.to)}`, why: 'It never said how it ended.' }
    default:
      return { icon: 'open', title: `Updating to ${short(u.to)}`, why: u.step ?? '' }
  }
}
