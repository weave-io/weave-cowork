import type { AccessItem, ThreadAgent } from '../../types'
import { formatTime } from '@/lib/format'

// Access in a thread (Connections): what each team agent may reach in its task, as the header's access chip lists it, and the words the access
// ask card says. Pure functions of what the server sent.

export interface AccessListItem extends AccessItem { agent: string }

/** Every agent's access in the thread, the ones that count first (standing and granted), then waiting, refused and ended. */
export function accessItems(agents: ThreadAgent[]): AccessListItem[] {
  const order: Record<string, number> = { standing: 1, granted: 0, asking: 2, refused: 3, ended: 4 }
  return agents.flatMap(a => (a.access ?? []).map(i => ({ ...i, agent: a.handle })))
    .sort((x, y) => (order[x.state] ?? 5) - (order[y.state] ?? 5))
}

const through = (i: AccessItem) => i.through ? ` · as CoWork, through ${i.through}` : ''
const at = (ms: number | null | undefined) => ms ? ` at ${formatTime(ms)}` : ''

/** The line under an item: its level, why it may (or may not) use it, and through which connection. */
export function accessLine(i: AccessItem): string {
  switch (i.state) {
    case 'standing': return `${i.level} · the project's standing access${through(i)}`
    case 'granted':
      if (i.because === 'standing') return `${i.level}, until this task ends · the project's standing access${through(i)}`
      return i.scope === 'project'
        ? `${i.level} · allowed by ${i.by ?? 'a lead'} for the project${at(i.at)}${through(i)}`
        : `${i.level}, until this task ends · allowed by ${i.by ?? 'someone'}${at(i.at)}${through(i)}`
    case 'asking': return `${i.level} · asked, waiting for ${i.waitingFor ?? 'an answer'}`
    case 'refused':
      return i.because === 'denied' ? `${i.level} · ${i.by ?? 'someone'} denied it`
        : i.because === 'unreachable' ? `${i.level} · no connection reaches it`
        : `${i.level} · not decided before the task ended`
    case 'ended': return i.endedBecause === 'disconnected' ? 'ended when its connection was removed' : 'ended when the thread was resolved'
    default: return i.level
  }
}

/** What an access ask's card says under its title: why, the level and for how long, and through which connection: as CoWork, or carried
 *  out by a connection service (ledger-service), which keeps its own credential; and when the tool's package says it always asks. */
export function accessAskWhy(meta: any): string {
  const d = meta?.details ?? {}
  const level = d.what ? (d.level === 'write' ? `write to ${d.what}` : `read ${d.what}`) : d.level ?? 'read'
  const how = d.service ? `carried out by ${d.service}, through ${d.through}` : d.through ? `as CoWork, through ${d.through}` : null
  return [meta?.why ? `“${meta.why}”` : null, `${level}, until this task ends`, d.alwaysAsks ? 'its package says this always asks, even where agents may write' : null, how]
    .filter(Boolean).join(' · ')
}

/** What an answered access ask says: who allowed it and for how long, or who denied it. */
export function accessAskAnswered(meta: any, by: string, agent: string): string {
  if (meta?.status === 'denied') return `${by} denied it · ${agent} was told`
  return `${by} allowed it ${meta?.answer === 'project' ? 'for the project' : 'for this task'}${at(meta?.answeredAt)}`
}

/** What CoWork looked up first to place an outside tool call (a file's shared drive), from its row's meta: each lookup's tool and what it
 *  said. Only well-formed ones; none for a row that looked nothing up. */
export function lookupsOf(meta: any): { tool: string; said: string }[] {
  return Array.isArray(meta?.lookups) ? meta.lookups.filter((l: any) => typeof l?.tool === 'string' && typeof l?.said === 'string') : []
}
