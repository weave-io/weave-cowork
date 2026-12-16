import { ref } from 'vue'

// Settings (docs/build/settings.md, slice 1): one page beside the rail at /settings/<section>, with its own list of sections grouped by what
// you're setting up. The list shows what each person may open today: the sections that were admin-only dialogs stay admin-only.

export type SettingsSection =
  | 'get-started' | 'profile' | 'agents' | 'where-agents-run' | 'models' | 'new-project' | 'people' | 'services' | 'connections' | 'canvas-packages'
  | 'general' | 'emoji' | 'updates' | 'audit' | 'memory'

export interface SettingsItem {
  /** the section, or `project` for a project's settings */
  id: SettingsSection | 'project'
  label: string
  path: string
  /** a project's id, for its item */
  projectId?: number
  /** a quiet number at the end: how many agents, how many people */
  count?: number
  /** a quiet word at the end, such as "lead" */
  note?: string
  /** an amber dot at the end, with what it means */
  dot?: string
  /** an action rather than a place (New project) */
  action?: boolean
  /** how far along it is, as a pill at the end ("1 of 5") */
  progress?: string
}
export interface SettingsGroup { label: string; items: SettingsItem[] }

export interface WhoAndWhat {
  isAdmin: boolean
  projects: { id: number; name: string; role: 'lead' | 'member' | null }[]
  agents: number
  people: number
  poolOffline: boolean
  updatesFailing: boolean
  /** how many of Get started's five are done (slice 4); null while that isn't known, and for anyone who isn't an admin */
  started?: number | null
}

const item = (id: SettingsSection, label: string, extra: Partial<SettingsItem> = {}): SettingsItem => ({ id, label, path: `/settings/${id}`, ...extra })

/** The section list, grouped as the brief says: Get started (admins, until it's done), You, Agents, Projects, People, Outside services, Server.
 *  Someone who isn't an admin sees only what they can use: Agents, their own machines, their projects and People. */
export function settingsGroups(w: WhoAndWhat): SettingsGroup[] {
  const groups: SettingsGroup[] = []
  if (w.isAdmin && w.started != null && w.started < 5) groups.push({ label: '', items: [item('get-started', 'Get started', { progress: `${w.started} of 5` })] })
  groups.push(
    { label: 'You', items: [item('profile', 'Profile and appearance')] },
    { label: 'Agents', items: [
      item('agents', 'Agents', { count: w.agents || undefined }),
      ...(w.isAdmin ? [
        item('where-agents-run', 'Where agents run', { dot: w.poolOffline ? 'A pool is offline' : undefined }),
        item('models', 'Models'),
      ] : [item('where-agents-run', 'Your machines')]),
      // memory's knobs: everyone sees them, each changes only their own (memory, slice 4)
      item('memory', 'Memory'),
    ] },
    { label: 'Projects', items: [
      ...w.projects.map(p => ({ id: 'project' as const, label: p.name, path: projectSettingsPath(p.id), projectId: p.id, note: p.role === 'lead' ? 'lead' : undefined })),
      item('new-project', 'New project', { action: true }),
    ] },
    { label: 'People', items: [item('people', 'People', { count: w.people || undefined }), ...(w.isAdmin ? [item('services', 'Services')] : [])] },
  )
  if (w.isAdmin) {
    groups.push({ label: 'Outside services', items: [item('connections', 'Connections'), item('canvas-packages', 'Canvas packages')] })
    groups.push({ label: 'Server', items: [item('general', 'General'), item('emoji', 'Emoji'), item('updates', 'Updates', { dot: w.updatesFailing ? 'Updates are failing' : undefined }), item('audit', 'Audit')] })
  }
  return groups
}

export const projectSettingsPath = (id: number) => `/settings/projects/${id}`

export interface SettingsPlace {
  /** null: the list on its own (a phone's first step); `agent`: one agent's page, under Agents; `new-agent`: New agent, under Agents */
  section: SettingsSection | 'project' | 'agent' | 'new-agent' | null
  projectId: number | null
  /** the agent's handle, on its page */
  agentHandle?: string
}

/** New agent, guided (slice 3): kind, who it is, where it runs, models, what it may do, review. */
export const newAgentPath = '/settings/agents/new'

/** The words under /settings/agents/ that are Settings' own addresses, not agents' pages. The server refuses them as a new agent's handle (keep
 *  this list and Api.Agents.cs's ReservedAgentHandles the same). */
export const reservedAgentHandles: readonly string[] = ['new']

/** An agent's page (slice 2): what it may do, where it runs, who it is and its activity. A handle can't start with @, so /settings/agents/@<handle>
 *  is always the agent's page too: an agent made as @new before the server refused that word keeps its handle (stored names stay) and its page is
 *  there. */
export const agentSettingsPath = (handle: string) =>
  reservedAgentHandles.includes(handle) ? `/settings/agents/@${encodeURIComponent(handle)}` : `/settings/agents/${encodeURIComponent(handle)}`

const SECTIONS: readonly string[] = ['get-started', 'profile', 'agents', 'where-agents-run', 'models', 'new-project', 'people', 'services', 'connections', 'canvas-packages', 'general', 'emoji', 'updates', 'audit', 'memory']

/** Where a path is in Settings: /settings, /settings/<section>, /settings/projects/<id>, /settings/agents/new, /settings/agents/<handle> (or @<handle>); null when
 *  it isn't Settings. An unknown section is the list. */
export function parseSettingsPath(path: string): SettingsPlace | null {
  const m = /^\/settings(?:\/(.*?))?\/?$/.exec(path)
  if (!m) return null
  const rest = m[1] ?? ''
  const project = /^projects\/(\d+)$/.exec(rest)
  if (project) return { section: 'project', projectId: Number(project[1]) }
  if (rest === 'agents/new') return { section: 'new-agent', projectId: null }     // before an agent's page: @new's page is /settings/agents/@new
  const agent = /^agents\/([^/]+)$/.exec(rest)
  if (agent) return { section: 'agent', projectId: null, agentHandle: decodeURIComponent(agent[1]).replace(/^@/, '') }
  return { section: SECTIONS.includes(rest) ? rest as SettingsSection : null, projectId: null }
}

/** An older address that is now in Settings: a project's /p/<id>, and the return from connecting a service (/?connected=, /?connection-error=). */
export function settingsRedirect(path: string, query: Record<string, unknown>): { path: string; query?: Record<string, string> } | null {
  const project = /^\/p\/(\d+)\/?$/.exec(path)
  if (project) return { path: projectSettingsPath(Number(project[1])) }
  const back = Object.fromEntries(['connected', 'connection-error'].filter(k => typeof query[k] === 'string').map(k => [k, query[k] as string]))
  if (Object.keys(back).length && !path.startsWith('/settings')) return { path: '/settings/connections', query: back }
  return null
}

/** The sections only admins open: someone else is told so, as the server would tell them. */
export const ADMIN_ONLY: readonly SettingsSection[] = ['get-started', 'models', 'services', 'connections', 'canvas-packages', 'general', 'emoji', 'updates', 'audit']

/** Where Settings opens on a computer (the list alone is a phone's first step): Get started for an admin until it's done, else Agents; null while
 *  an admin's Get started isn't known yet. */
export function settingsHome(isAdmin: boolean, started: number | null): string | null {
  if (!isAdmin) return '/settings/agents'
  if (started == null) return null
  return started < 5 ? '/settings/get-started' : '/settings/agents'
}

export interface RailDot {
  /** `attention`: amber, something needs an admin; `get-started`: the accent, Get started isn't done */
  tone: 'attention' | 'get-started'
  /** what it means, for the dot's aria-label: "Get started: 2 of 5 done", "A pool is offline" */
  label: string
}
/** The dot on the rail's Settings gear, for admins only (mockups/cowork/settings.html, a fresh server): amber when a pool is offline or updates
 *  are failing, else the accent while Get started isn't done; none once it's done, or while that isn't known. Its words say everything it stands for. */
export function railDot(w: Pick<WhoAndWhat, 'isAdmin' | 'poolOffline' | 'updatesFailing' | 'started'>): RailDot | null {
  if (!w.isAdmin) return null
  const attention = [w.poolOffline && 'A pool is offline', w.updatesFailing && 'Updates are failing'].filter((x): x is string => !!x)
  const started = w.started != null && w.started < 5 ? `Get started: ${w.started} of 5 done` : null
  const label = [...attention, ...(started ? [started] : [])].join('; ')
  return label ? { tone: attention.length ? 'attention' : 'get-started', label } : null
}

/** Where "← <server name>" goes: the last place outside Settings (a channel, a thread, Activity…), or the start. */
export const returnTo = ref<string | null>(null)
