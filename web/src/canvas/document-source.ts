// Where a Document canvas lives, in words (writing together): its source and its named versions, without the editor. The Document kind
// (./document-kind) shows these as its byline; kept apart so what only words a source doesn't load the editors, the store and the hub with it.

export interface DocumentSource {
  kind: 'cowork' | 'artifact' | 'repository'; artifactId?: number; version?: number; latest?: number; path?: string; title?: string
  /** a repository's file: where it is, and what changed outside since it was read */
  repository?: string; branch?: string; revision?: string
  outside?: { revision: string; at: number; changes: { was: string[]; now: string[] }[] } | null
  editors?: number[]
  written?: { branch: string; commit: string | null; at: number; pullRequest: string | null } | null
  requestedBy?: number | null; standing?: boolean; lead?: boolean
}
/** A named version: a name on one of the document's versions, the stream version it was named at (`version`). */
export interface NamedVersion { number: number; name: string; by: number; at: number; artifactVersion?: number | null; version: number }

/** Where a document lives, for its byline: "In CoWork", "from report.md v3", "report.md · saved as v4" once it was saved as a version. */
export function sourceWords(s: DocumentSource | undefined, versions: NamedVersion[] = []): string {
  if (s?.kind === 'repository') return `${s.repository?.split('/').pop() ?? 'a repository'} · ${s.branch}`
  if (s?.kind !== 'artifact') return 'In CoWork'
  const file = s.path?.split('/').pop() ?? s.title ?? 'an artifact'
  const saved = [...versions].reverse().find(v => v.artifactVersion != null)
  return saved ? `${file} · saved as v${saved.artifactVersion}` : `from ${file} v${s.version}`
}
