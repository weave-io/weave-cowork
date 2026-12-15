import { ref } from 'vue'
import { get } from './api'
import { store } from './store'
import type { Member } from './types'

// Settings › Agents (docs/build/settings.md, slice 4): an admin sees every agent; anyone else sees the team agents in their projects and their own
// agents, which is what they can use. All, Team, Personal and Yours narrow the list.

export type AgentFilter = 'all' | 'team' | 'personal' | 'yours'
export const AGENT_FILTERS: { id: AgentFilter; label: string }[] = [
  { id: 'all', label: 'All' }, { id: 'team', label: 'Team' }, { id: 'personal', label: 'Personal' }, { id: 'yours', label: 'Yours' },
]
export interface Viewer {
  meId: number | null
  isAdmin: boolean
  /** the agents enabled in your projects; null while they aren't known */
  inYourProjects: ReadonlySet<number> | null
}
const isTeam = (a: Member) => a.placement === 'pool'
// a team agent's owner is only whoever made it: it answers to its projects, so it's nobody's own
const isYours = (a: Member, meId: number | null) => !isTeam(a) && a.ownerId != null && a.ownerId === meId

/** The agents someone sees in Settings, before any filter. */
export function agentsYouSee(members: Member[], v: Viewer): Member[] {
  const agents = members.filter(m => m.kind === 'agent' && !m.removed)
  if (v.isAdmin) return agents
  return agents.filter(a => isYours(a, v.meId) || (isTeam(a) && !!v.inYourProjects?.has(a.id)))
}

/** One of All, Team, Personal and Yours. */
export function filterAgents(agents: Member[], filter: AgentFilter, meId: number | null): Member[] {
  if (filter === 'team') return agents.filter(isTeam)
  if (filter === 'personal') return agents.filter(a => !isTeam(a))
  if (filter === 'yours') return agents.filter(a => isYours(a, meId))
  return agents
}

/** The agents enabled in the projects you're in (each project's settings say which), for someone who isn't an admin. */
export const inYourProjects = ref<ReadonlySet<number> | null>(null)
export async function loadAgentsInYourProjects(): Promise<void> {
  if (store.isAdmin) return
  try {
    const answers = await Promise.all(store.projects.map(p => get<{ agents: { id: number }[] }>(`/projects/${p.id}`).catch(() => ({ agents: [] }))))
    inYourProjects.value = new Set(answers.flatMap(a => a.agents.map(x => x.id)))
  } catch { /* the list shows your own agents meanwhile */ }
}
