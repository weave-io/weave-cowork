// Automations: what the web app says about an automation. An automation is never a member; it is the author of what it posts (store.authorById).

/** An automation as the bootstrap gives it: the author of what it posts, the channel it watches and the agents it gives work to. */
export interface AutomationAuthor {
  id: number; kind: 'automation'; displayName: string; removed: boolean
  projectId: number; channelId: number | null; state: 'on' | 'off' | 'draft' | 'paused'; agentIds: number[]
  /** a form (its trigger): in the composer's + of its channel while it's on */
  form?: FormSpec | null
  /** what starts it, and a reaction's emoji: what the line under a channel's composer says it watches */
  trigger?: TriggerKind; emoji?: string | null
}

/** What an automation does in a channel, said under its composer: "watches this channel", "watches 🐛 reactions here", "posts here". */
export function watchesLine(a: Pick<AutomationAuthor, 'trigger' | 'emoji'>): string {
  switch (a.trigger) {
    case 'reaction': return `watches ${a.emoji ?? ''} reactions here`
    case 'resolved': return 'watches resolved threads here'
    case 'waiting': return 'watches asks that wait here'
    case 'post': case undefined: return 'watches this channel'
    default: return 'posts here'
  }
}

/** The automation whose run started a thread (a thread root's threadAutomation): its run and who answers its agents' asks. */
export interface ThreadAutomation { automationId: number; name: string; n: number; forId: number | null; forName: string | null; answers: 'person' | 'leads' }

/** An automation's post (its meta.automation): which automation, its run, who answers, and the agent its step gave the work to. */
export interface AutomationPostMeta {
  id: number; name: string; n: number; forId: number | null; forName: string | null; answers: 'person' | 'leads'; agentId?: number | null
  /** a post that joined this thread's run: which run it joined, the post, its key, who wrote it and when, and the window */
  grouped?: { joined: number; postId: number; key: string | null; authorId: number | null; at: number; window: number } | null
  /** an automation's own post rather than an instruction: the post a scheduled run opens its thread with, or a Post step's words */
  kind?: 'opening' | 'post' | 'draft'
  /** a draft's card: the agent that drafted it, and the project */
  draftedBy?: number; projectId?: number
}

/** An automation as a project's list and the builder read it. */
export interface AutomationView {
  id: number; name: string; state: 'on' | 'off' | 'draft' | 'paused'; version: number
  /** paused: why (its agent can't take work in the project any more), and since when */
  pausedWhy?: string | null; pausedAt?: number | null
  /** an agent's draft: the agent that drafted it, and the thread it drafted it in */
  draftedBy?: string | null; draftedIn?: number | null
  /** a schedule's next due time */
  nextDue?: number | null
  trigger: {
    kind: TriggerKind; channelId: number; channel: string | null
    /** a reaction: its emoji; an ask that waits: how long, in minutes */
    emoji?: string | null; waitMinutes?: number | null
    /** a resolved thread: only when this agent resolved it (null: any) */
    resolvedBy?: number | null; resolvedByHandle?: string | null
    form?: FormSpec | null
    author: { kind: 'anyone' | 'person' | 'service'; id: number | null; name: string | null }
    contains: string | null; notAReply: boolean; groupBy: 'commit' | 'author' | null; windowMinutes: number
    /** a schedule: its days (0 Sunday … 6 Saturday), its time ("16:00") and its time zone (null: the server's) */
    days?: number[] | null; at?: string | null; timeZone?: string | null
    /** a webhook: the payload's conditions, and the field that makes two deliveries the same work */
    where?: { field: string; equalTo: string }[] | null; groupField?: string | null
  }
  runsAnHour: number
  steps: StepView[]
  whoAnswers: { kind: 'person' | 'leads' | 'caused'; personId: number | null; name: string | null }
  madeBy: number; madeByName: string | null; savedAt: number
  runsThisWeek: number; lastRunAt: number | null; failedRuns: number
}

/** A step as the list and the builder read it: Give work (an agent, an instruction), an approval (a question, its answers' words) or a post
 *  (a channel, and fixed text or the answer of an earlier Give work step's agent). */
export interface StepView {
  kind: 'giveWork' | 'approval' | 'post' | 'webhook'; agentId?: number | null; agent?: string | null; instruction?: string | null
  question?: string | null; yes?: string | null; no?: string | null; channelId?: number | null; channel?: string | null; text?: string | null; answerOf?: number | null
  url?: string | null; whenResolved?: boolean | null
}
/** What the builder sends: Save automation. */
export interface AutomationBody {
  name: string
  trigger: { kind: TriggerKind; form: FormSpec; channelId: number | null; emoji: string; waitMinutes: number; resolvedBy: number | null; author: { kind: 'anyone' | 'person' | 'service'; id: number | null }; contains: string | null; notAReply: boolean; groupBy: 'commit' | 'author' | 'field' | null; windowMinutes: number
    days: number[]; at: string; timeZone: string | null; where: { field: string; equalTo: string }[]; groupField: string | null }
  runsAnHour: number
  steps: { kind: 'giveWork' | 'approval' | 'post' | 'webhook'; agentId?: number | null; instruction?: string; question?: string; yes?: string; no?: string; channelId?: number | null; text?: string | null; answerOf?: number | null
    url?: string; whenResolved?: boolean }[]
  whoAnswers: { kind: 'person' | 'leads' | 'caused'; personId: number | null }
}
/** What starts an automation. A reaction, a resolved thread and an ask that waits may watch one channel or the whole project (channel 0). */
export type TriggerKind = 'post' | 'schedule' | 'webhook' | 'form' | 'reaction' | 'resolved' | 'waiting' | 'joined'
/** The triggers that may watch the whole project rather than one channel. */
export const projectWide = (k: TriggerKind) => k === 'reaction' || k === 'resolved' || k === 'waiting'
/** "1 hour", "90 minutes", "2 days" */
export function waitLine(minutes: number): string {
  const [n, unit] = minutes % 1440 === 0 ? [minutes / 1440, 'day'] : minutes % 60 === 0 ? [minutes / 60, 'hour'] : [minutes, 'minute']
  return `${n} ${unit}${n === 1 ? '' : 's'}`
}
/** A form: its title and its questions. */
export interface FormSpec { title: string; questions: { label: string; long: boolean; required: boolean }[] }
/** What Try it on past events found: the runs it would have made in 14 days, and what it passed over. */
export interface Replay {
  since: number; channel: string | null; kind: string; runs: number; joined: number; skipped: number; didntMatch: number
  items: { at: number; outcome: 'start' | 'join' | 'skip'; postId: number | null; author: string | null; excerpt: string | null; key: string | null; joins: number | null; what: string | null }[]
}

/** The variables an instruction may use: each names something about the trigger post, never pastes it. */
export const variables = [
  { key: 'post.link', says: 'the post this thread hangs off' },
  { key: 'post.author', says: 'who wrote it' },
  { key: 'post.channel', says: 'where' },
] as const
/** When someone joins the project there's no post: the variables name who joined. */
export const personVariables = [
  { key: 'person.name', says: 'who joined' },
  { key: 'person.handle', says: 'their handle' },
] as const

const DAYS = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday']
/** "every Friday at 16:00", "every day at 09:00", "every weekday at 09:00", "on Monday and Thursday at 10:00" */
export function scheduleLine(days: number[], at: string): string {
  const d = [...new Set(days)].sort()
  const when = d.length === 7 ? 'every day' : d.join() === '1,2,3,4,5' ? 'every weekday' : d.length === 1 ? `every ${DAYS[d[0]]}`
    : `on ${d.slice(0, -1).map(x => DAYS[x]).join(', ')} and ${DAYS[d[d.length - 1]]}`
  return `${when} at ${at}`
}

/** "When checkout-app CI posts in #deploys and it says “failed”", or "Every Friday at 16:00" */
export function whenLine(a: Pick<AutomationView, 'trigger'>): string {
  const t = a.trigger
  if (t.kind === 'schedule') { const s = scheduleLine(t.days ?? [], t.at ?? ''); return s[0].toUpperCase() + s.slice(1) }
  if (t.kind === 'form') return `When someone fills in the form “${t.form?.title ?? 'a form'}” in #${t.channel ?? 'a channel'}`
  const where = t.channelId ? `in #${t.channel ?? 'a channel'}` : 'anywhere in the project'
  if (t.kind === 'reaction') return `When someone reacts ${t.emoji ?? ''} to a post ${where}`
  if (t.kind === 'resolved') return t.resolvedBy ? `When ${t.resolvedByHandle ?? 'an agent'} resolves a thread ${where}` : `When a thread is resolved ${where}`
  if (t.kind === 'waiting') return `When an ask waits longer than ${waitLine(t.waitMinutes ?? 60)} ${where}`
  if (t.kind === 'joined') return 'When someone joins the project'
  if (t.kind === 'webhook') return `When its webhook gets a delivery${(t.where ?? []).length ? ` with ${(t.where ?? []).map(w => `${w.field} “${w.equalTo}”`).join(' and ')}` : ''}`
  const who = t.author.kind === 'anyone' ? 'someone' : t.author.name ?? (t.author.kind === 'service' ? 'a service' : 'someone')
  const verb = t.notAReply ? 'posts' : 'posts or replies'
  return `When ${who} ${verb} in #${t.channel ?? 'a channel'}${t.contains ? ` and it says “${t.contains}”` : ''}`
}

/** "then give the work to fixer", "then scribe writes it up, Rosa approves, it posts in #general" */
export function thenLine(a: Pick<AutomationView, 'steps'>, approver = 'who answers'): string {
  if (a.steps.length === 0) return 'then nothing'
  if (a.steps.every(s => s.kind === 'giveWork')) {
    const agents = a.steps.map(s => s.agent ?? 'an agent')
    return `then give the work to ${agents.length === 1 ? agents[0] : `${agents.slice(0, -1).join(', ')} and ${agents[agents.length - 1]}`}`
  }
  const parts = a.steps.map(s => s.kind === 'giveWork' ? `give the work to ${s.agent ?? 'an agent'}`
    : s.kind === 'approval' ? `${approver} approves`
    : s.kind === 'webhook' ? `${s.whenResolved ? 'when the thread is resolved, ' : ''}send to ${hostOf(s.url ?? '')}`
    : s.answerOf ? `post ${a.steps[s.answerOf - 1]?.agent ?? 'the agent'}'s answer in #${s.channel ?? 'a channel'}` : `post in #${s.channel ?? 'a channel'}`)
  return `then ${parts.length === 1 ? parts[0] : `${parts.slice(0, -1).join(', ')} and ${parts[parts.length - 1]}`}`
}

/** The automation in one sentence, as its project's list reads it. */
/** The host an address goes to, as the allowed list names it ("status.lumen.dev", with ":port" when it has one). */
export function hostOf(url: string): string {
  try { return new URL(url.replace(/[{}]/g, '')).host } catch { return url }
}

export const sentence = (a: Pick<AutomationView, 'trigger' | 'steps'> & { whoAnswers?: { name: string | null } }) => `${whenLine(a)}, ${thenLine(a, a.whoAnswers?.name ?? 'who answers')}.`

/** Whom a run's asks go to, said short: "Rosa", or "the leads" when the automation names them (or the person it named has left). */
export const answersName = (t: { forName: string | null; answers: 'person' | 'leads' }) => t.answers === 'leads' ? (t.forName ? `the leads (${t.forName})` : 'the leads') : t.forName ?? 'nobody'

/** "Rosa's automation", or "the leads' automation" when it names them; a name's possessive in English. */
export const whose = (name: string | null) => name ? `${name}${name.endsWith('s') ? '’' : '’s'} automation` : 'an automation'

/** The instruction with its variables marked, to show them as chips: [text, false] runs and [variable, true] ones. */
export function instructionParts(text: string): [string, boolean][] {
  const parts: [string, boolean][] = []
  const rx = /\{\s*(post\.link|post\.author|post\.channel|person\.name|person\.handle)\s*\}/g
  let at = 0
  for (const m of text.matchAll(rx)) {
    if (m.index! > at) parts.push([text.slice(at, m.index), false])
    parts.push([m[1], true])
    at = m.index! + m[0].length
  }
  if (at < text.length) parts.push([text.slice(at), false])
  return parts
}

/** The run line on a thread an automation started: "Rosa's automation · run 41 · fixer's asks go to Rosa". */
export function runLine(m: { name: string; n: number; forName: string | null; answers: 'person' | 'leads' }, agent: string | null): string {
  return `${m.answers === 'leads' ? 'the leads’ automation' : whose(m.forName)} · run ${m.n} · ${agent ? `${agent}’s asks` : 'asks'} go to ${answersName(m)}`
}

/** A run as the Runs screen and the run page read it. */
export interface RunView {
  n: number; version: number; state: 'running' | 'finished' | 'failed' | 'grouped' | 'skipped'
  /** what started it: a post, its schedule's time, or a delivery to its webhook */
  cause?: 'post' | 'schedule' | 'webhook'
  postId: number | null; threadId: number | null; forId: number | null; forName: string | null; answers: 'person' | 'leads'
  startedAt: number; endedAt: number | null; why: string | null; key: string | null; joined: number | null
  trigger: { authorId: number; author: string | null; channelId: number; channel: string | null; excerpt: string | null; threadTitle: string | null } | null
  steps: { k: number; kind: 'giveWork' | 'approval' | 'post' | 'webhook'; state: 'sent' | 'waiting' | 'answered' | 'done' | 'failed'; agentId: number | null; agent: string | null; why: string | null; at: number }[]
}
/** One line of a run's stream on the run page: a command a step sent, or an event. */
export interface RunEvent { at: number; kind: 'command' | 'event'; name: string; detail: string; position: number; k?: number | null }
/** A webhook's delivery as the builder lists it: when, whether it matched its conditions, or why it was refused. */
export interface Delivery { at: number; webhookId: string | null; state: 'received' | 'refused'; matched: boolean; reason: string | null; key: string | null }

/** A run's state as its pill says it. */
export const runPill = (s: RunView['state']) => ({ running: 'running', finished: 'done', failed: 'failed', grouped: 'grouped', skipped: 'skipped' }[s])

/** Why a step was refused, as people read it (Give work's refusals). */
export function refusalLine(why: string | null, agent: string | null): string {
  const a = agent ?? 'the agent'
  switch (why) {
    case 'owner': return `${a} takes work only from its owner here`
    case 'members': return `${a} takes work only from the project's people`
    case 'runner': return `${a} has no runner`
    case 'noagent': return `${a} was removed`
    case 'nopost': case 'the trigger post was deleted': return 'the post was deleted'
    default: return why ?? 'it failed'
  }
}

/** The line under a run on the Runs screen: what came of it. */
export function runOutcome(r: RunView): string {
  if (r.state === 'grouped') return `Grouped into run ${r.joined}: ${r.key?.startsWith('author:') ? 'same author' : `same commit ${r.key ?? ''}`.trim()}`
  if (r.state === 'skipped') return r.why === 'posted in one of its own runs' ? 'Skipped: posted in one of its own runs (no loops)' : `Skipped: ${r.why ?? 'the hourly limit'}`
  const failed = r.steps.find(s => s.state === 'failed')
  if (r.state === 'failed') return `Step ${failed?.k ?? '?'} failed: ${refusalLine(failed?.why ?? r.why, failed?.agent ?? null)}`
  const agents = r.steps.filter(s => s.state === 'done').map(s => s.agent).filter(Boolean)
  if (r.state === 'running') return agents.length ? `${agents.join(', ')} · working` : 'Starting…'
  return agents.length ? `${agents.join(', ')} took it${r.trigger?.threadTitle ? ` · “${r.trigger.threadTitle}”` : ''}` : 'Every step finished'
}

/** The Runs screen's rows: each run, with runs skipped for the hourly limit one after another folded into one row. */
export type RunRow = { kind: 'run'; run: RunView } | { kind: 'skipped'; runs: RunView[] }
export function runRows(runs: RunView[]): RunRow[] {
  const rows: RunRow[] = []
  for (const r of runs) {
    const last = rows[rows.length - 1]
    const limit = r.state === 'skipped' && r.why === 'the hourly limit'
    if (limit && last?.kind === 'skipped') last.runs.push(r)
    else if (limit && last?.kind === 'run' && last.run.state === 'skipped' && last.run.why === 'the hourly limit') rows[rows.length - 1] = { kind: 'skipped', runs: [last.run, r] }
    else rows.push({ kind: 'run', run: r })
  }
  return rows
}

/** An approval's card (a post of kind 'approval'): the automation asks who answers for its run. */
export interface ApprovalMeta {
  automationId: number; name: string; n: number; k: number; steps: number | null; yes: string; no: string
  forId: number | null; forName: string | null; expiresAt: number | null; status: 'pending' | 'given' | 'declined' | 'expired'; answeredBy?: number | null; answeredAt?: number | null
}
