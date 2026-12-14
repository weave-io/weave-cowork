import { memberById } from '../../store'
import type { ThreadAgent, TurnUsage } from '../../types'

// What a thread's header and the line under its composer say about each agent's harness session: where it works, whether it's online and
// what it's doing. Shared by the session line, the workspace button and the thread's ⋯ menu.

/** "/home/alex/.bin/opencode acp" → "opencode acp": the executable's name, then its arguments. */
export function shortCommand(cmd: string[]) {
  const [exe = '', ...rest] = cmd
  return [exe.split(/[\\/]/).pop(), ...rest].join(' ')
}

/** a team agent's sandbox's pool has been gone longer than the grace period (brief 1.1) */
export const poolOffline = (a: ThreadAgent) => a.sandbox?.poolOfflineSince != null

/** where the agent works: "sandbox on pool-01", "sandbox was on pool-01", "unsandboxed on build-01", or nothing yet */
export function where(a: ThreadAgent): string {
  if (a.placement === 'pool') {
    if (!a.sandbox?.pool) return ''
    return a.sandbox.state === 'lost' ? `sandbox was on ${a.sandbox.pool}` : `sandbox on ${a.sandbox.pool}${poolOffline(a) ? ' (offline)' : ''}`
  }
  const host = a.workspace?.host ?? a.runnerHost
  return host ? `${a.workspace?.sandboxed ? 'sandboxed' : 'unsandboxed'} on ${host}` : ''
}
/** whether "where" is something to notice: an offline pool, a lost sandbox, or an unsandboxed workspace */
export const whereWarns = (a: ThreadAgent) => a.placement === 'pool' ? poolOffline(a) || a.sandbox?.state === 'lost' : !a.workspace?.sandboxed

// a team agent is online in a thread while its sandbox's runner is connected; a personal agent while its runner is
const isOnline = (a: ThreadAgent) => a.placement === 'pool' ? a.online : memberById(a.id)?.online ?? a.online

export function dot(a: ThreadAgent): 'online' | 'working' | 'waiting' | 'offline' {
  if (a.pausedBy) return 'offline'
  if (a.placement === 'pool' && !a.online) return ['waiting', 'starting', 'resuming', 'running'].includes(a.sandbox?.state ?? '') ? 'waiting' : 'offline'
  return !isOnline(a) ? (a.queued > 0 ? 'waiting' : 'offline') : a.busy ? 'working' : 'online'
}
export function status(a: ThreadAgent): string {
  if (a.pausedBy) return `paused by ${a.pausedBy}`
  if (a.placement === 'pool' && !a.online && poolOffline(a) && a.sandbox?.state === 'waiting') return `waiting for ${a.sandbox.pool}`
  if (a.placement === 'pool' && !a.online && a.sandbox?.state === 'running') return `reconnecting to ${a.sandbox.pool}…`
  if (a.placement === 'pool' && !a.online)
    return ({ offline: `${a.sandbox?.pool ?? 'its pool'} is offline`, lost: 'sandbox lost', waiting: 'waiting for room', starting: 'starting…', resuming: 'resuming…', suspending: 'stopping…', suspended: 'stopped, volume kept', failed: "couldn't start", deleting: 'deleting its volume', kept: 'stopped, volume kept', deleted: 'done, volume deleted' } as Record<string, string>)[a.sandbox?.state ?? ''] ?? 'starting…'
  if (!isOnline(a)) return a.queued > 0 ? 'waiting for the runner' : 'offline'
  if (a.busy) return 'working…'
  return a.queued > 0 ? 'queued' : 'idle'
}

/** what the thread's agents have used through the gateway, all together: "8,768 tokens · $0.04", or nothing */
export function usage(agents: ThreadAgent[]): string {
  const used = agents.filter(a => a.usage?.tokens)
  if (!used.length) return ''
  const tokens = used.reduce((n, a) => n + a.usage!.tokens, 0)
  const costs = used.filter(a => a.usage!.cost != null)
  const cost = costs.length ? costs.reduce((n, a) => n + a.usage!.cost!, 0) : null
  return `${tokens.toLocaleString()} tokens${cost != null ? ` · $${cost.toFixed(2)}` : ''}`
}

/** The thread composer's placeholder: a reply sent while an agent works waits for that turn to end (Deliveries), so it says so. */
export function replyPlaceholder(agents: ThreadAgent[]): string {
  const working = agents.filter(a => a.busy && !a.pausedBy)
  if (!working.length) return 'Reply in thread…'
  return working.length === 1 ? `Queue a reply for when ${working[0].handle} finishes…` : 'Queue a reply for when they finish…'
}

/** 41,234 → "41k tokens", 1,520 → "1.5k tokens", 820 → "820 tokens": how much a turn used, at a glance */
export function tokensShort(n: number): string {
  if (n < 1000) return `${n} tokens`
  const k = n / 1000
  return `${k < 10 ? Math.round(k * 10) / 10 : Math.round(k)}k tokens`
}

/** Under the reply that ends a team agent's turn: "Claude Code · claude-sonnet-5-5 · 41k tokens" (what answered, and whose models it used) */
export const turnUsageLine = (u: TurnUsage) => [u.harness, u.model, tokensShort(u.tokens)].filter(Boolean).join(' · ')
