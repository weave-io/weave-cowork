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
