import type { Post } from '../../types'
import toolVerbs from './tool-verbs.json'

// The live line (the refresh's switch 5): a run of an agent's tool calls in a thread reads as quiet rows under one live line while it works,
// and folds into one summary line ("Read 5 files · ran 2 commands · 14 s") once it's done.

/** A run of tool calls by one agent, one after another in the thread, or any other post on its own. */
export type Segment = { kind: 'tools'; agentId: number; posts: Post[] } | { kind: 'post'; post: Post }

/** a tool call the agent makes (a sandbox's setup command has its own row, with its output; so does what it did in an outside tool through
 *  CoWork, "Commented on LUM-142 in Linear · as CoWork · asked by Rosa", which stays in sight) */
export const isToolCall = (p: Post) => p.kind === 'tool' && !p.meta?.output && !p.meta?.outside

/** The thread's replies as segments: consecutive tool calls by the same agent become one run. */
export function segments(replies: Post[]): Segment[] {
  const out: Segment[] = []
  for (const p of replies) {
    const prev = out.at(-1)
    if (isToolCall(p) && prev?.kind === 'tools' && prev.agentId === p.authorId) prev.posts.push(p)
    else if (isToolCall(p)) out.push({ kind: 'tools', agentId: p.authorId, posts: [p] })
    else out.push({ kind: 'post', post: p })
  }
  return out
}

export const isRunning = (p: Post) => p.meta?.status !== 'completed' && p.meta?.status !== 'failed'

const KINDS: Record<string, { one: string; many: (n: number) => string; doing: string }> = {
  read: { one: 'read 1 file', many: n => `read ${n} files`, doing: 'Reading' },
  edit: { one: 'edited 1 file', many: n => `edited ${n} files`, doing: 'Editing' },
  execute: { one: 'ran 1 command', many: n => `ran ${n} commands`, doing: 'Running' },
  search: { one: 'searched once', many: n => `searched ${n} times`, doing: 'Searching' },
  fetch: { one: 'fetched 1 page', many: n => `fetched ${n} pages`, doing: 'Fetching' },
  delete: { one: 'deleted 1 file', many: n => `deleted ${n} files`, doing: 'Deleting' },
  think: { one: 'thought once', many: n => `thought ${n} times`, doing: 'Thinking' },
}
const OTHER = { one: 'used 1 tool', many: (n: number) => `used ${n} tools`, doing: 'Using' }
const kindOf = (p: Post) => KINDS[p.meta?.toolKind] ? p.meta.toolKind as string : 'other'

/** "Read 5 files · ran 2 commands · 1 failed": what a finished run did, in the order it first did each thing. */
export function summary(posts: Post[]): string {
  const counts = new Map<string, number>()
  for (const p of posts) counts.set(kindOf(p), (counts.get(kindOf(p)) ?? 0) + 1)
  const parts = [...counts].map(([k, n]) => { const w = KINDS[k] ?? OTHER; return n === 1 ? w.one : w.many(n) })
  const failed = posts.filter(p => p.meta?.status === 'failed').length
  if (failed) parts.push(`${failed} failed`)
  const text = parts.join(' · ')
  return text.charAt(0).toUpperCase() + text.slice(1)
}

// A harness titles a tool call either by what it acts on ("src/refunds.ts", OpenCode) or as a phrase that starts with its own verb
// ("Read src/refunds.ts", "Write src/refunds.test.ts", Claude Code). The verb is the capitalised first word: a command a harness runs
// ("grep -n refund src", "find . -name '*.ts'") starts in lowercase and stays as it is. The verbs (and their -ing forms) are one list with
// the server's audit (AuditProjection, ToolTitles.cs), which embeds tool-verbs.json: change them there, and keep the rule the same on both sides.
const VERBS: Record<string, string> = toolVerbs
const ownVerb = (title: string): { verb: string; what: string } | null => {
  const m = /^([A-Z][a-z]+)(?:\s+(.*))?$/s.exec(title)
  return m && VERBS[m[1]] ? { verb: m[1], what: m[2] ?? '' } : null
}

/** A tool call's row: its verb or kind ("read", or null when the title is only that) and what it acted on, saying the verb once. */
export function toolLine(p: Post): { label: string | null; what: string } {
  const own = ownVerb(p.body)
  if (own) return { label: own.verb.toLowerCase(), what: own.what }
  const label = kindOf(p) === 'other' ? 'tool' : p.meta.toolKind as string
  return { label: label === p.body.toLowerCase() ? null : label, what: p.body }
}

/** What the live line says the agent is doing: its newest running tool call ("Reading src/refunds.ts"), or "Thinking" between them. */
export function ticker(posts: Post[]): string {
  const p = [...posts].reverse().find(isRunning)
  if (!p) return 'Thinking'
  const own = ownVerb(p.body)
  if (own) return `${VERBS[own.verb]}${own.what ? ` ${own.what}` : ''}`
  const w = KINDS[kindOf(p)] ?? OTHER
  const what = p.body && p.body.toLowerCase() !== (p.meta?.toolKind ?? '') ? ` ${p.body}` : ''
  return w === OTHER && !what ? 'Using a tool' : `${w.doing}${what}`
}

/** "14 s", "2 min": how long from the run's first call to `until` (the next post, or now while it runs) */
export function took(posts: Post[], until: number): string {
  const s = Math.max(0, Math.round((until - (posts[0]?.createdAt ?? until)) / 1000))
  return s >= 60 ? `${Math.round(s / 60)} min` : `${s} s`
}
