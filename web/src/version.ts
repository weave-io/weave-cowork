// Which version of CoWork this server runs (Hosting, ideas/version-and-updates): the commit it was built from and that commit's date. A version
// is named "14 Dec 2026 · 4f2c9e1"; the date is the commit's, in UTC, so everyone reading a bug report sees the same one.

export interface ServerVersion { commit: string | null; shortCommit: string | null; date: number | null }

const day = new Intl.DateTimeFormat('en-GB', { day: 'numeric', month: 'short', year: 'numeric', timeZone: 'UTC' })

/** "14 Dec 2026 · 4f2c9e1"; "4f2c9e1" without a date; null for a build that knew no version. */
export function versionLabel(v: ServerVersion | null | undefined): string | null {
  if (!v?.shortCommit) return null
  return v.date != null ? `${day.format(new Date(v.date))} · ${v.shortCommit}` : v.shortCommit
}

/** What the copy button puts on the clipboard, for a bug report: "CoWork 14 Dec 2026 (4f2c9e1…)", with the whole commit. */
export function versionForReport(v: ServerVersion | null | undefined): string {
  if (!v?.commit) return 'CoWork, a build without a version'
  return v.date != null ? `CoWork ${day.format(new Date(v.date))} (${v.commit})` : `CoWork ${v.commit}`
}

// A runner's or a pool's version beside the server's (ideas/version-and-updates, decision 7): what it said when it last connected, and how it
// stands beside the server's by the commit's date. The server compares; these say it in words.

/** What the server says about a runner's version (Where agents run, an agent's activity). */
export interface RunnerVersion {
  commit: string | null; shortCommit: string | null; date: number | null
  /** same, older, newer or different from the server's; unsaid: it doesn't say its version; null: the server knows no version of its own */
  compared: 'same' | 'older' | 'newer' | 'different' | 'unsaid' | null
  /** what it stops, when it's older: "Preview’s actions need a newer runner." */
  stops: string | null
}

/** Runners and pools say their version from this day's builds on; one that doesn't is from before. */
export const RUNNERS_SAY_THEIR_VERSION_SINCE = '15 Dec 2026'

/** "Runner 2 Dec 2026 · 1b7d3e0 · older than the server"; "Runner from before 15 Dec 2026 · it doesn’t say its version". */
export function runnerVersionLine(v: RunnerVersion): string {
  if (v.compared === 'unsaid' || !v.shortCommit) return `Runner from before ${RUNNERS_SAY_THEIR_VERSION_SINCE} · it doesn’t say its version`
  const label = `Runner ${versionLabel(v)}`
  const beside = { same: 'same as the server', older: 'older than the server', newer: 'newer than the server', different: 'a different build from the server' }
  return v.compared ? `${label} · ${beside[v.compared]}` : label
}

/** Whether the line is flagged: an older runner, or one that doesn't say its version (it's from before versions, so older too). */
export const runnerVersionFlagged = (v: RunnerVersion) => v.compared === 'older' || v.compared === 'unsaid'

/** What to do about a flagged runner, and what it stops when the server knows: "Preview’s actions need a newer runner. Rosa updates cowork-runner
 * on rosa-laptop." Said to its owner, "Update cowork-runner on rosa-laptop." */
export function runnerVersionAdvice(v: RunnerVersion, where: { host: string | null; owner?: string | null; isYou?: boolean }): string | null {
  if (!runnerVersionFlagged(v)) return null
  const on = where.host ? ` on ${where.host}` : ''
  const todo = where.isYou || !where.owner ? `Update cowork-runner${on}.` : `${where.owner} updates cowork-runner${on}.`
  return v.stops ? `${v.stops} ${todo}` : todo
}

// A sandbox's runner is its sandbox image's build: the pool starts each sandbox from the image, so an older runner there means an older image on
// the pool's machine, which an admin updates. Sandboxes pick it up as they start or resume (a resume starts a new container on the same volume).

/** What to do about the flagged runners of a pool's sandboxes that start from `image`, once per image: "Preview’s actions need a newer runner.
 * Update cowork-sandbox-opencode:2.4.1 on build-box: sandboxes pick it up as they start or resume." */
export function sandboxImageAdvice(versions: RunnerVersion[], where: { image: string | null; host: string | null }): string | null {
  const flagged = versions.filter(runnerVersionFlagged)
  if (!flagged.length) return null
  const stops = flagged.map(v => v.stops).find(s => s) ?? null
  const todo = `Update ${where.image ?? 'the sandbox image'}${where.host ? ` on ${where.host}` : ''}: sandboxes pick it up as they start or resume.`
  return stops ? `${stops} ${todo}` : todo
}
