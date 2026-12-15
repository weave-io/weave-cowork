import { computed, ref } from 'vue'
import { get } from './api'
import { store } from './store'

// Settings › Get started (docs/build/settings.md, slice 4; the prototype mockups/cowork/settings.html, step 3): five things an admin does to get
// a server ready for agents, each worked out from what the server already knows. The server is set up once you're signed in as its admin; an
// agent, a project and people besides you are in the bootstrap; an invite made and a git host connected are two small reads.

export type StartItemId = 'server' | 'agent' | 'project' | 'people' | 'git-host'
export interface StartFacts {
  agents: number
  projects: number
  /** people on the server, you included */
  people: number
  /** a live invite link exists */
  invited: boolean
  /** a connection to a git host (a repository host, such as GitHub) */
  gitHost: boolean
}
export interface StartItem { id: StartItemId; done: boolean }

/** The five, in the order Get started lists them: set up the server, add your first agent, make a project, invite people, connect a git host. */
export function startItems(f: StartFacts): StartItem[] {
  return [
    { id: 'server', done: true },
    { id: 'agent', done: f.agents > 0 },
    { id: 'project', done: f.projects > 0 },
    { id: 'people', done: f.people > 1 || f.invited },
    { id: 'git-host', done: f.gitHost },
  ]
}
export const START_TOTAL = 5
export const startDone = (f: StartFacts) => startItems(f).filter(i => i.done).length

// what the bootstrap doesn't say, for admins: read when Settings opens, and again after inviting or connecting
const extra = ref<{ invited: boolean; gitHost: boolean } | null>(null)
let loading: Promise<void> | null = null
export function loadStartFacts(): Promise<void> {
  if (!store.isAdmin) return Promise.resolve()
  loading ??= (async () => {
    try {
      const [invites, connections] = await Promise.all([
        get<unknown[]>('/invites'),
        get<{ connections: { group: string | null }[] }>('/connections?reach=false'),
      ])
      extra.value = { invited: invites.length > 0, gitHost: connections.connections.some(c => c.group === 'repository-host') }
    } catch { /* Get started stays out of the list until it's known */ } finally { loading = null }
  })()
  return loading
}

/** Everything Get started knows, or null while it isn't known yet (and always for someone who isn't an admin). */
export const startFacts = computed<StartFacts | null>(() => !store.isAdmin || !extra.value ? null : {
  agents: store.members.filter(m => m.kind === 'agent' && !m.removed).length,
  projects: store.projects.length,
  people: store.members.filter(m => m.kind === 'person' && !m.removed).length,
  ...extra.value,
})
/** How many of the five are done, or null while that isn't known. */
export const startProgress = computed(() => startFacts.value ? startDone(startFacts.value) : null)
