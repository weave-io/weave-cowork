import { reactive } from 'vue'
import { whyNot, type HarnessProfile, type ModelProvider } from './modelProviders'
import { reservedAgentHandles } from './settings'

// New agent, guided (docs/build/settings.md, slice 3; the prototype mockups/cowork/settings.html, steps 4–8 and 11): kind, who it is, where it
// runs, models (team agents only), what it may do, review, with a summary beside the steps that says how the agent will work and what's still
// missing. It sends the commands that exist today: add a pool, add a model provider, make a project, add the agent, enable it in projects.
// The draft lives here, outside the page, so going elsewhere in Settings and coming back finds it as it was.

export type AgentKind = 'team' | 'personal'
export type StepName = 'Kind' | 'Who it is' | 'Where it runs' | 'Models' | 'What it may do' | 'Review'

export interface Draft {
  kind: AgentKind | null
  step: number
  handle: string; about: string; instructions: string
  /** a personal agent: its harness command and agent folder on its machine, the machine (one of yours that's connected, or null: another), who
   *  gives it work in its projects, and the channels outside projects it joins */
  harnessCommand: string; agentFolder: string; machine: string | null; takesWorkFrom: 'owner' | 'members'; channels: number[]
  /** a team agent: its harness profile (and for "your own image", the command and the image), its model provider and model */
  profileId: string; ownHarness: string; image: string; providerId: number | null; model: string
  /** the projects to enable it in, by id */
  projects: number[]
  recordToolOutput: boolean
  /** the agent CoWork knows how to make that this draft sets up ('librarian': the built-in librarian, Settings › Agents' card), and the name it's
   *  shown by; null and '' for any other agent */
  builtIn: 'librarian' | null
  displayName: string
}

export const blankDraft = (): Draft => ({
  kind: null, step: 0, handle: '', about: '', instructions: '',
  harnessCommand: 'opencode acp', agentFolder: '', machine: null, takesWorkFrom: 'owner', channels: [],
  profileId: 'opencode-2.4.1', ownHarness: 'opencode acp', image: 'cowork-sandbox-opencode:2.4.1', providerId: null, model: '',
  projects: [], recordToolOutput: false, builtIn: null, displayName: '',
})

/** What the server says about the built-in librarian (GET /api/agents/built-in): set up (its agent id) or not, and what its form starts from. */
export interface BuiltInLibrarian { agentId: number | null; handle: string; displayName: string; about: string; instructions: string }

/** Set up the built-in librarian: a team agent's draft, at Who it is, prefilled with its handle, its name, and CoWork's instructions. Its harness
 *  and model are the admin's to pick; it needs no project, since a lead's turning a project's library on enables it there. */
export function librarianDraft(l: BuiltInLibrarian): Draft {
  return { ...blankDraft(), kind: 'team', step: 1, handle: l.handle, displayName: l.displayName, about: l.about, instructions: l.instructions, builtIn: 'librarian' }
}

/** The draft New agent works on, kept while you go elsewhere in Settings; Cancel and a created agent start a new one. */
export const draft = reactive<Draft>(blankDraft())
export function discardDraft() { Object.assign(draft, blankDraft()) }
/** Something has been typed: Escape no longer throws it away. */
export const typedSomething = (d: Draft) => [d.handle, d.about, d.instructions, d.agentFolder].some(s => s.trim() !== '')

export const stepsFor = (kind: AgentKind | null): StepName[] => kind === 'team'
  ? ['Kind', 'Who it is', 'Where it runs', 'Models', 'What it may do', 'Review']
  : ['Kind', 'Who it is', 'Where it runs', 'What it may do', 'Review']

/** "@Reviewer " → "reviewer": how people will mention it. */
export const handleOf = (name: string) => name.trim().replace(/^@/, '').toLowerCase()
/** What the server accepts as a member's handle. */
export const validHandle = (h: string) => /^[a-z0-9][a-z0-9_-]{1,30}$/.test(h)

/** What a project gives the agents enabled in it, as New agent shows it before the agent exists: its leads, people and channels, and its standing
 *  access (repositories and tools), network list and budget. */
export interface ProjectReach {
  id: number; name: string; leads: string[]; people: number; channels: string[]
  repositories: { name: string; detail: string }[]; tools: { name: string; detail: string }[]; network: string[]; budget: string
}
/** What GET /api/projects/{id} and GET /api/projects/{id}/tools answer, as far as New agent reads them. */
export interface ProjectAnswer {
  id: number; name: string
  folders: { kind: string; name: string; url: string | null; branch: string | null; path: string | null; host: string | null; resource: { id: string } | null }[]
  people: { id: number; role: string }[]
  channels: { name: string; kind: string }[]
  locked: { network: string[]; budget: { monthTokens: number | null; monthUsd: number | null; usedTokens: number; usedCost: number | null; costReported: boolean } }
}
export interface ToolsAnswer { tools: { name: string; kindName: string | null; noun: string | null; writes: boolean; accountWide: boolean }[] }

export function projectReach(p: ProjectAnswer, tools: ToolsAnswer | null, nameOf: (memberId: number) => string): ProjectReach {
  const b = p.locked.budget
  const usd = b.costReported && b.monthUsd != null
  const cap = usd ? b.monthUsd : b.monthTokens, used = usd ? b.usedCost ?? 0 : b.usedTokens
  const fmt = (n: number) => usd ? `$${n.toFixed(2)}` : `${Math.round(n).toLocaleString('en')} tokens`
  return {
    id: p.id, name: p.name,
    leads: p.people.filter(x => x.role === 'lead').map(x => nameOf(x.id)),
    people: p.people.length,
    channels: p.channels.filter(c => c.kind !== 'voice').map(c => `#${c.name}`),
    repositories: p.folders.map(f => f.kind === 'repository'
      ? { name: f.resource?.id ?? f.url ?? f.name, detail: `its own cowork/<thread> branch off ${f.branch ?? 'main'} in each thread` }
      : { name: f.path ?? f.name, detail: `a folder on ${f.host ?? 'one machine'}` }),
    tools: (tools?.tools ?? []).map(t => ({
      name: `${t.kindName ?? 'Tool'} · ${t.accountWide ? 'account-wide' : `${t.name}${t.noun ? ` ${t.noun}` : ''}`}`,
      detail: t.writes && !t.accountWide ? 'reads and writes without asking' : 'reads without asking; writes go through an ask',
    })),
    network: p.locked.network,
    budget: cap != null ? `${fmt(used)} of ${fmt(cap)} this month` : `No monthly cap (${fmt(used)} so far)`,
  }
}

/** What New agent knows besides the draft: the handles already taken, the pools online, the harness and model provider picked, and the projects
 *  it's to be enabled in (each once it has loaded). */
export interface Facts {
  you: string
  takenHandles: string[]
  onlinePools: string[]
  providers: number
  profile: HarnessProfile | null
  provider: ModelProvider | null
  projects: ProjectReach[]
}

/** What's still missing, by step, in the words the summary's amber list uses. */
export function missing(d: Draft, f: Facts): Partial<Record<StepName, string>> {
  const m: Partial<Record<StepName, string>> = {}
  if (!d.kind) m['Kind'] = 'Pick a kind'
  const h = handleOf(d.handle)
  if (!h) m['Who it is'] = 'Give it a name'
  else if (!validHandle(h)) m['Who it is'] = 'Its name: 2–31 lowercase letters, numbers, - and _'
  else if (reservedAgentHandles.includes(h)) m['Who it is'] = `@${h} is the address of New agent in Settings`
  else if (f.takenHandles.includes(h)) m['Who it is'] = d.builtIn ? `@${h} is taken: give the librarian another name` : `@${h} is taken`
  if (d.kind === 'team') {
    if (f.profile?.ownImage && (!d.image.trim() || !d.ownHarness.trim())) m['Where it runs'] = 'Add its harness command and sandbox image'
    else if (!f.onlinePools.length) m['Where it runs'] = 'No pool online yet'
    if (!f.providers) m['Models'] = 'No model provider yet'
    else if (!f.provider || (f.profile && whyNot(f.profile, f.provider))) m['Models'] = 'Pick a model provider'
    else if (!d.model.trim()) m['Models'] = 'Pick a model'
    if (!d.projects.length && !d.builtIn) m['What it may do'] = 'Enable it in a project'
  }
  if (d.kind === 'personal') {
    if (!d.harnessCommand.trim()) m['Where it runs'] = 'Add its harness command'
    else if (!d.agentFolder.trim()) m['Where it runs'] = 'Add its agent folder'
  }
  return m
}

export interface SummaryLine {
  key: 'kind' | 'runs' | 'harness' | 'models' | 'takesWorkFrom' | 'asks' | 'standing' | 'spends'
  label: string; value: string
  /** miss: still needed (amber); tbd: not decided yet (quiet) */
  state: '' | 'miss' | 'tbd'
  /** the value is a command or a model's name */
  mono?: boolean
}

const unique = (xs: string[]) => [...new Set(xs)]
const either = (xs: string[]) => xs.length < 2 ? xs.join('') : `${xs.slice(0, -1).join(', ')} or ${xs[xs.length - 1]}`

/** "How @reviewer will work": the summary beside the steps, which fills in as the draft does. */
export function summary(d: Draft, f: Facts): SummaryLine[] {
  const team = d.kind === 'team', personal = d.kind === 'personal'
  const line = (key: SummaryLine['key'], label: string, value: string, state: SummaryLine['state'] = '', mono = false): SummaryLine => ({ key, label, value, state: d.kind ? state : 'tbd', mono })
  const on = f.projects.filter(p => d.projects.includes(p.id))
  const names = on.map(p => p.name)
  const lines: SummaryLine[] = [
    line('kind', 'Kind', team ? 'Team agent' : personal ? 'Personal agent, yours' : 'Not picked yet'),
    line('runs', 'Runs', team ? (f.onlinePools.length ? `A fresh sandbox per thread, on ${either(f.onlinePools)}` : 'Needs a pool')
      : personal ? `On ${d.machine ?? 'the machine you connect'}, in ${d.agentFolder.trim() || 'its agent folder'}` : '—',
      (team && !f.onlinePools.length) || (personal && !d.agentFolder.trim()) ? 'miss' : ''),
    team ? line('harness', 'Harness', f.profile?.ownImage ? d.ownHarness : f.profile?.label ?? '—', '', !!f.profile?.ownImage)
      : line('harness', 'Harness', personal ? d.harnessCommand : '—', '', personal),
  ]
  if (team) {
    const ready = f.provider && d.model.trim() && !(f.profile && whyNot(f.profile, f.provider))
    lines.push(line('models', 'Models', ready ? `${d.model.trim()} from ${f.provider!.name}, through CoWork's gateway. The sandbox never sees the key.` : 'Needs a model provider', ready ? '' : 'miss'))
  } else if (personal) lines.push(line('models', 'Models', 'Whatever its harness is signed in to on your machine'))
  lines.push(line('takesWorkFrom', 'Takes work from', team ? (names.length ? `Anyone in ${names.join(', ')}` : d.builtIn ? 'Anyone in a project whose lead turns its library on' : 'Nobody yet: enable it in a project')
    : personal ? (d.takesWorkFrom === 'owner' ? 'Only you' : `Anyone in ${names.length ? names.join(', ') : 'the projects it’s in'}`) : '—',
    team && !names.length && !d.builtIn ? 'miss' : ''))
  const leads = unique(on.flatMap(p => p.leads))
  lines.push(line('asks', 'Its asks go to', team ? (leads.length ? `Whoever started the thread; then ${either(leads)} (lead) after 30 min` : 'Whoever started the thread, then the project’s leads')
    : personal ? `You, ${f.you}, always` : 'Depends on the kind'))
  const standing = on.flatMap(p => [...p.repositories.map(r => r.name), ...p.tools.map(t => t.name)])
  lines.push(line('standing', 'May use without asking', on.length ? (standing.length ? unique(standing).join(', ') : 'Nothing yet: each project’s lead adds repositories and tools')
    : team ? 'The standing access of the projects it’s in' : personal ? 'Whatever you can on your machine' : '—'))
  if (team) lines.push(line('spends', 'Spends', on.length ? on.map(p => `${p.name}: ${p.budget}`).join('; ') : 'From each project’s budget'))
  return lines
}

