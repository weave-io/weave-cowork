<script setup lang="ts">
import { computed, onMounted, ref, watch, type Component } from 'vue'
import { GitBranch, Folder, Plus, Settings2, Hash, Volume2, Lock, X, ChevronLeft, ShieldAlert, Pause, Play, FileText, FileDiff, Globe, ListChecks } from 'lucide-vue-next'
import { get, post, put, del, ApiError } from '../api'
import { store, memberById, openModal } from '../store'
import { useRouter } from 'vue-router'
import { isPhone } from '../layout'
import MemberAvatar from '../components/MemberAvatar.vue'
import StatusDot from '../components/StatusDot.vue'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { ErrorNote } from '@/components/ui/error-note'
import { Spinner } from '@/components/ui/spinner'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { confirmAction } from '@/components/ui/confirm'
import { Switch } from '@/components/ui/switch'
import CanvasKindIcon from '../components/canvas/CanvasKindIcon.vue'
import { RelativeTime } from '@/components/ui/relative-time'
import { answersFor, canTurnOn, librarian, others as otherLibrarians, type ProjectLibrary } from '../library'

// A project's settings (Settings › Projects): what isn't conversation. Its repositories and folders (and where agents cloned them), its people with their roles, its agents with
// where they run, who they take work from and who they ask, and the rules in force. Leads and admins change it.
interface Settings {
  id: number; name: string; about: string; role: 'lead' | 'member' | null; canEdit: boolean
  folders: { id: number; name: string; kind: string; url: string | null; branch: string | null; path: string | null; host: string | null; addedBy: string; places: { host: string | null; location: string | null; agent: string }[]; cantReach: string[]
    startsThreads: boolean; resource: { id: string; kind: string } | null }[]
  /** the repository hosts the company's connections serve (Connections): sandboxes reach them through CoWork, not the network list */
  gitHosts?: string[]
  people: { id: number; role: 'lead' | 'member' }[]
  agents: { id: number; handle: string; displayName: string; ownerId: number; ownerName: string; runnerHost: string | null; online: boolean; takesWorkFrom: 'owner' | 'members'; sandboxed: boolean; canChange: boolean
    placement?: 'runner' | 'pool'; pools?: string[] | null }[]
  channels: { id: number; name: string; kind: string; isPrivate: boolean }[]
  rules: string[]
  locked: {
    network: string[]; setupCommand: string | null; paused: { by: string; at: number } | null
    budget: { monthTokens: number | null; monthUsd: number | null; threadTokens: number | null; threadUsd: number | null; month: string; usedTokens: number; usedCost: number | null; costReported: boolean; byAgent: { handle: string; tokens: number; cost: number | null }[] }
  }
}
const props = defineProps<{ projectId: number }>()
const router = useRouter()
const s = ref<Settings | null>(null), error = ref(''), notFound = ref(false)
async function load() {
  try { s.value = await get(`/projects/${props.projectId}`); notFound.value = false }
  catch (e) { if (e instanceof ApiError && e.status === 404) notFound.value = true; else error.value = e instanceof ApiError ? e.message : 'Try again.' }
}
onMounted(load)
// someone changed the server (a person, an agent, a channel or this project): read it again
watch(() => [store.projects, store.channels, store.members], load)

const leadNames = computed(() => (s.value?.people ?? []).filter(p => p.role === 'lead').map(p => memberById(p.id)?.displayName).filter(Boolean).join(' and '))
const roleLine = computed(() => s.value?.role === 'lead' ? 'you lead it' : s.value?.role === 'member' ? "you're a contributor" : store.isAdmin ? "you're an admin" : '')
const hosts = (w: Settings['folders'][number]) => [...new Set(w.places.map(p => p.host).filter(Boolean))] as string[]
const parts = (t: string) => t.split('`').map((text, i) => ({ text, code: i % 2 === 1 }))

async function guard(fn: () => Promise<unknown>) {
  error.value = ''
  try { await fn(); await load() } catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' }
}
// people
const others = computed(() => store.members.filter(m => m.kind === 'person' && !m.removed && !s.value?.people.some(p => p.id === m.id)))
const addPersonId = ref('')
const addPerson = (v: unknown) => guard(async () => { if (v) await put(`/projects/${props.projectId}/members/${v}`, { role: 'member' }); addPersonId.value = '' })
const removePerson = (id: number) => guard(() => del(`/projects/${props.projectId}/members/${id}`))
// agents
const setGrant = (agentId: number, v: unknown) => guard(() => put(`/projects/${props.projectId}/agents/${agentId}`, { takesWorkFrom: v }))
async function removeAgent(a: Settings['agents'][number]) {
  if (!(await confirmAction({ title: `Take ${a.handle} out of ${s.value?.name}?`, body: 'It stops taking work in this project’s channels. Its threads stay.', confirmLabel: 'Take it out', destructive: true }))) return
  await guard(() => del(`/projects/${props.projectId}/agents/${a.id}`))
}
// round 2: the sandboxes' network list and setup command, the budget, pausing
const newHost = ref(''), setup = ref(''), caps = ref({ monthTokens: '', monthUsd: '', threadTokens: '', threadUsd: '' }), savedWhat = ref('')
// the page reloads whenever the server changes; a field someone is typing in keeps what they typed until they save it
const setupEdited = ref(false), capsEdited = ref(false)
let applying = false
watch(setup, () => { if (!applying) setupEdited.value = true }, { flush: 'sync' })
watch(caps, () => { if (!applying) capsEdited.value = true }, { deep: true, flush: 'sync' })
watch(s, v => {
  if (!v) return
  applying = true
  if (!setupEdited.value) setup.value = v.locked.setupCommand ?? ''
  const b = v.locked.budget, str = (n: number | null) => n == null ? '' : String(n)
  if (!capsEdited.value) caps.value = { monthTokens: str(b.monthTokens), monthUsd: str(b.monthUsd), threadTokens: str(b.threadTokens), threadUsd: str(b.threadUsd) }
  applying = false
})
const num = (x: string) => x.trim() === '' ? null : Number(x.replace(/[,$\s]/g, ''))
const setHosts = (hosts: string[]) => guard(() => put(`/projects/${props.projectId}/network`, { hosts }))
const addHost = () => guard(async () => { if (newHost.value.trim()) await put(`/projects/${props.projectId}/network`, { hosts: [...s.value!.locked.network, newHost.value.trim()] }); newHost.value = '' })
const saveSetup = () => guard(async () => { await put(`/projects/${props.projectId}/setup`, { command: setup.value }); setupEdited.value = false; savedWhat.value = 'setup' })
const saveBudget = () => guard(async () => {
  await put(`/projects/${props.projectId}/budget`, { monthTokens: num(caps.value.monthTokens), monthUsd: num(caps.value.monthUsd), threadTokens: num(caps.value.threadTokens), threadUsd: num(caps.value.threadUsd) })
  capsEdited.value = false; savedWhat.value = 'budget'
})
async function togglePause() {
  if (!s.value) return
  if (s.value.locked.paused) return guard(() => post(`/projects/${props.projectId}/resume`))
  if (!(await confirmAction({ title: `Pause ${s.value.name}'s agents?`, body: 'Every sandbox in the project stops (volumes are kept) and new messages wait until you resume.', confirmLabel: 'Pause all agents', destructive: true }))) return
  await guard(() => post(`/projects/${props.projectId}/pause`))
}
// what the budget card shows: dollars when the provider reports cost, else tokens
const meter = computed(() => {
  const b = s.value?.locked.budget; if (!b) return null
  const usd = b.costReported && b.monthUsd != null
  const cap = usd ? b.monthUsd : b.monthTokens, used = usd ? b.usedCost ?? 0 : b.usedTokens
  const fmt = (n: number) => usd ? `$${n.toFixed(2)}` : `${Math.round(n).toLocaleString()} tokens`
  return { label: cap != null ? `${fmt(used)} of ${fmt(cap)}` : `${fmt(used)} this month`, pct: cap ? Math.min(100, used / cap * 100) : 0, usd,
    parts: b.byAgent.map(a => ({ handle: a.handle, text: usd ? `$${(a.cost ?? 0).toFixed(2)}` : `${a.tokens.toLocaleString()} tokens`, pct: cap ? Math.min(100, (usd ? a.cost ?? 0 : a.tokens) / cap * 100) : 0 })) }
})
// canvases (mockups/cowork/canvas-kinds.html, step 2): the kinds CoWork draws itself, always on, and each canvas package's kind, which a lead turns
// on or off for the project (Enable canvas package). Agents here see the kinds that are on through cowork_canvas_kinds.
interface ProjectCanvases {
  canChange: boolean
  builtIn: { id: string; label: string; summary: string; viewers: string[] }[]
  packages: { id: string; kind: string; label: string; summary: string | null; version: string; publisher: string | null; icon: string | null; shipsWithCoWork: boolean; reads: string[]; enabled: boolean }[]
}
const cv = ref<ProjectCanvases | null>(null), savedKind = ref<string | null>(null)
async function loadCanvases() { try { cv.value = await get(`/projects/${props.projectId}/canvases`) } catch { /* the page says why when the project can't load */ } }
onMounted(loadCanvases)
watch(() => [store.canvasKindsVersion, props.projectId], loadCanvases)
const chips = (viewers: string[]) => viewers.includes('html') ? 'html · md · …' : viewers.join(' · ')
// a built-in kind's icon and chip: the artifact's are its viewers; Changes (and later Preview) are kinds of their own
const BUILT_IN_ICONS: Record<string, Component> = { changes: FileDiff, preview: Globe }
const builtInChip = (k: { id: string; viewers: string[] }) => k.viewers.length ? chips(k.viewers) : k.id
const from = (p: ProjectCanvases['packages'][number]) =>
  `${p.label} ${p.version} · ${p.shipsWithCoWork ? 'ships with CoWork' : `custom${p.publisher ? `, ${p.publisher}` : ''}`} · reads ${p.reads.length ? p.reads.join(', ') : 'nothing'}`
async function choose(p: ProjectCanvases['packages'][number], on: boolean) {
  error.value = ''; savedKind.value = null
  const was = p.enabled; p.enabled = on
  try { await put(`/projects/${props.projectId}/canvas-packages/${p.id}`, { enabled: on }); savedKind.value = p.id }
  catch (e) { p.enabled = was; error.value = e instanceof ApiError ? e.message : 'Try again.' }
}
// the library (Library, docs/build/library.md slice 2): a lead turns it on, which gives the librarian role to the built-in librarian unless they
// give it to another team agent enabled in the project; everyone in the project sees who holds it
const lib = ref<ProjectLibrary | null>(null), savedLib = ref(false), givingRole = ref(false)
async function loadLibrary() { try { lib.value = await get(`/projects/${props.projectId}/library`) } catch { /* the page says why when the project can't load */ } }
onMounted(loadLibrary)
watch(() => [store.projects, store.members, props.projectId], loadLibrary)
const holderLine = computed(() => lib.value ? librarian(lib.value) : null)
async function changeLibrary(change: { on?: boolean; holderId?: number }) {
  error.value = ''; savedLib.value = false
  try { lib.value = await put(`/projects/${props.projectId}/library`, change); savedLib.value = true; givingRole.value = false }
  catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.'; await loadLibrary() }
}
// repositories and folders
const adding = ref(false), wsKind = ref<'repository' | 'folder'>('repository'), wsName = ref(''), wsUrl = ref(''), wsBranch = ref('main'), wsPath = ref(''), wsHost = ref('')
const addFolder = () => guard(async () => {
  await post(`/projects/${props.projectId}/folders`, wsKind.value === 'repository'
    ? { kind: 'repository', name: wsName.value || 'app', url: wsUrl.value, branch: wsBranch.value }
    : { kind: 'folder', name: wsName.value || 'folder', path: wsPath.value, host: wsHost.value })
  adding.value = false; wsName.value = ''; wsUrl.value = ''; wsPath.value = ''; wsHost.value = ''
})
// standing access (Connections): "Add a repository" picks from what the company's connections reach; "Start threads with it" says whether a
// thread's workspace starts with the repository or empty (the agent clones it through CoWork when it needs it)
interface Available { repositories: { resource: string; name: string; url: string; defaultBranch: string; isPrivate: boolean; connection: string; inProject: boolean }[]; errors: string[] }
const picking = ref(false), available = ref<Available | null>(null), savedStart = ref<number | null>(null)
const company = computed(() => store.serverName || 'The company')
const possessive = computed(() => company.value.endsWith('s') ? `${company.value}'` : `${company.value}'s`)
async function addRepository() {
  if (!s.value?.gitHosts?.length) { adding.value = true; return }
  picking.value = true; available.value = null
  try { available.value = await get(`/projects/${props.projectId}/repositories/available`) } catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.'; picking.value = false }
}
const pick = (r: Available['repositories'][number]) => guard(async () => {
  await post(`/projects/${props.projectId}/folders`, { kind: 'repository', name: r.name, url: r.url, branch: r.defaultBranch })
  picking.value = false
})
async function setStart(w: Settings['folders'][number], on: boolean) {
  error.value = ''; savedStart.value = null
  const was = w.startsThreads; w.startsThreads = on
  try { await put(`/projects/${props.projectId}/folders/${w.id}/start`, { startsThreads: on }); savedStart.value = w.id }
  catch (e) { w.startsThreads = was; error.value = e instanceof ApiError ? e.message : 'Try again.' }
}
// the project's tools (Connections): teams a lead picks from the company's tool connections, its standing access for tools. Agents read them
// without asking, and write without asking only where "Agents may write" is on; anything else is an ask. A connection's account-wide resource
// (what names no team: Linear's projects and documents) is picked the same way, read only: writes there always ask (decided 15 December 2026)
interface ProjectTool { connectionId: number; resource: string; name: string; key: string | null; writes: boolean; kind: string | null; kindName: string | null; noun: string | null; through: string; accountWide: boolean; says: string | null }
interface ProjectToolsCard { canEdit: boolean; company: string; connections: number; tools: ProjectTool[] }
interface AvailableTools { tools: { connectionId: number; resource: string; name: string; key: string | null; noun: string | null; connection: string; kindName: string; inProject: boolean; accountWide: boolean; says: string | null }[]; errors: string[] }
const tc = ref<ProjectToolsCard | null>(null), toolPicking = ref(false), availableTools = ref<AvailableTools | null>(null), savedTool = ref<string | null>(null)
async function loadTools() { try { tc.value = await get(`/projects/${props.projectId}/tools`) } catch { /* the page says why when the project can't load */ } }
onMounted(loadTools)
watch(() => [store.projects, store.channels, store.members, props.projectId], loadTools)
const toolKey = (t: { connectionId: number; resource: string }) => `${t.connectionId}:${t.resource}`
const toolPath = (t: { connectionId: number; resource: string }) => `/projects/${props.projectId}/tools/${t.connectionId}/${encodeURIComponent(t.resource)}`
async function addTool() {
  toolPicking.value = true; availableTools.value = null
  try { availableTools.value = await get(`/projects/${props.projectId}/tools/available`) } catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.'; toolPicking.value = false }
}
const pickTool = (t: AvailableTools['tools'][number]) => guard(async () => {
  await post(`/projects/${props.projectId}/tools`, { connectionId: t.connectionId, resource: t.resource })
  toolPicking.value = false; await loadTools()
})
async function setWrites(t: ProjectTool, on: boolean) {
  error.value = ''; savedTool.value = null
  const was = t.writes; t.writes = on
  try { await put(`${toolPath(t)}/writes`, { writes: on }); savedTool.value = toolKey(t) }
  catch (e) { t.writes = was; error.value = e instanceof ApiError ? e.message : 'Try again.' }
}
async function removeTool(t: ProjectTool) {
  if (!(await confirmAction({ title: `Take ${t.kindName} · ${t.name} out of ${s.value?.name}?`, body: 'Agents here ask for it again when they need it. What they already did in it stays.', confirmLabel: 'Take it out', destructive: true }))) return
  await guard(async () => { await del(toolPath(t)); await loadTools() })
}
const toolName = (t: ProjectTool) => `the ${t.name} ${t.noun ?? ''}`.trimEnd()
const toolsFoot = computed(() => {
  const tools = tc.value?.tools ?? [], writing = tools.filter(t => t.writes)
  const list = (xs: string[]) => xs.length < 2 ? xs.join('') : `${xs.slice(0, -1).join(', ')} and ${xs[xs.length - 1]}`
  const writes = !writing.length ? 'A write (a comment, a state change) is an ask to whoever answers for the agent.'
    : writing.length === tools.length ? `Agents write to ${list(writing.map(toolName))} as CoWork without asking.`
    : `Agents write to ${list(writing.map(toolName))} as CoWork without asking; a write anywhere else is an ask to whoever answers for the agent.`
  const nouns = [...new Set(tools.filter(t => !t.accountWide && t.noun).map(t => t.noun as string))]
  const wide = tools.some(t => t.accountWide) ? ` Account-wide reads cover what names no ${nouns.length ? list(nouns).replace(/ and ([^ ]+)$/, ' or $1') : 'other resource'}; writes there always ask.` : ''
  return `${tools.length ? writes + wide + ' ' : ''}Anything else in ${possessive.value} connections, an agent asks for.`
})
async function removeFolder(w: Settings['folders'][number]) {
  if (!(await confirmAction({ title: `Remove ${w.name}?`, body: 'New threads won’t work on it. Clones and worktrees on machines stay where they are.', confirmLabel: 'Remove', destructive: true }))) return
  await guard(() => del(`/projects/${props.projectId}/folders/${w.id}`))
}
</script>
<template>
  <section class="flex min-h-0 min-w-0 flex-col" aria-label="Project settings" data-testid="project-settings-page">
    <header class="flex h-12 shrink-0 items-center gap-2.5 border-b border-border px-3 sm:px-4">
      <Button v-if="isPhone" variant="toolbar-icon" size="toolbar-lg" aria-label="Back to settings" data-testid="settings-list-back" @click="router.push('/settings')"><ChevronLeft :size="18" /></Button>
      <Settings2 :size="16" class="text-muted" aria-hidden="true" />
      <h2 class="m-0 text-[15px] font-semibold whitespace-nowrap" data-testid="project-title">{{ s?.name ?? '' }}</h2>
      <span v-if="s" class="truncate border-l border-border pl-2.5 text-[13px] text-muted" data-testid="project-role">Project settings<template v-if="roleLine"> · {{ roleLine }}</template></span>
      <Button v-if="s?.canEdit" size="sm" variant="outline" class="ml-auto" :class="!s.locked.paused && 'text-error-text'" data-testid="pause-agents" @click="togglePause">
        <component :is="s.locked.paused ? Play : Pause" :size="14" />{{ s.locked.paused ? 'Resume agents' : 'Pause all agents' }}</Button>
    </header>
    <div v-if="s?.locked.paused" class="flex items-center gap-2 border-b border-border px-4 py-2 text-[13px]" style="background: color-mix(in srgb, var(--idle) 10%, transparent)" data-testid="paused-banner">
      <Pause :size="14" class="text-idle-text" aria-hidden="true" />Agents paused by {{ s.locked.paused.by }}. Their sandboxes are stopped (volumes kept) and new messages wait.
    </div>

    <div class="thin-scrollbar min-h-0 flex-1 overflow-auto px-4 pt-[22px] pb-12 sm:px-7">
      <p v-if="notFound" class="text-[13px] text-muted">This project doesn't exist, or you aren't in it.</p>
      <Spinner v-else-if="!s" />
      <div v-else class="flex max-w-[880px] flex-col gap-4">
        <p v-if="s.about" class="m-0 text-[13.5px] text-muted" data-testid="project-about">{{ s.about }}</p>
        <ErrorNote v-if="error" :message="error" />

        <!-- repositories (standing access) and folders -->
        <div class="card" data-testid="folders">
          <div class="card-head"><h3>Repositories</h3><span class="desc">{{ s.gitHosts?.length ? 'Standing access: agents here use these without asking' : 'What agents work on. Each thread gets its own workspace on a branch.' }}</span>
            <Button v-if="s.canEdit && !adding && !picking" variant="outline" size="sm" class="ml-auto" data-testid="add-folder" @click="addRepository"><Plus :size="14" />Add a repository</Button>
            <span v-else-if="!s.canEdit" class="pill ml-auto">Only a lead can change these</span></div>
          <p v-if="!s.folders.length && !adding && !picking" class="row text-[13px] text-muted">No repository: each thread starts with an empty workspace.</p>
          <div v-for="w in s.folders" :key="w.id" class="row flex items-start gap-3" data-testid="folder" :data-kind="w.kind" :data-repository="w.resource?.id">
            <span class="icon"><GitBranch v-if="w.kind === 'repository'" :size="15" /><Folder v-else :size="15" /></span>
            <div class="min-w-0 flex-1">
              <div class="flex flex-wrap items-center gap-1.5 text-[13.5px]">
                <template v-if="w.resource"><b>{{ w.resource.id }}</b><code class="code">{{ w.branch }}</code></template>
                <template v-else><b>{{ w.name }}</b>
                  <template v-if="w.kind === 'repository'"><code class="code">{{ w.url }}</code>·<code class="code">{{ w.branch }}</code></template>
                  <template v-else><code class="code">{{ w.path }}</code> on {{ w.host }}</template></template>
              </div>
              <p class="m-0 text-xs text-muted" v-if="w.resource">{{ possessive }} {{ w.resource.kind }} · agents push to <code class="code">cowork/&lt;thread&gt;</code> branches only · added by {{ w.addedBy }}</p>
              <p class="m-0 text-xs text-muted" v-else-if="w.kind === 'repository'">Repository · agents write to <code class="code">cowork/&lt;thread&gt;</code> branches, never to {{ w.branch }} · added by {{ w.addedBy }}</p>
              <p class="m-0 text-xs text-muted" v-else>Folder on a machine · only agents whose runner is on {{ w.host }} can use it · added by {{ w.addedBy }}</p>
              <p v-for="(p, i) in w.places" :key="i" class="m-0 truncate text-xs text-muted" data-testid="folder-place" :title="p.location ?? ''">{{ w.kind === 'repository' ? 'Cloned' : 'Used' }} by {{ p.agent }} on {{ p.host ?? 'its runner' }}: <code class="code">{{ p.location }}</code></p>
            </div>
            <span v-if="!w.resource" class="pill shrink-0" data-testid="folder-cloned">{{ hosts(w).length ? `${w.kind === 'repository' ? 'cloned' : 'used'} on ${hosts(w).join(', ')}` : w.kind === 'repository' ? 'not cloned yet' : 'not used yet' }}</span>
            <span v-if="w.kind === 'repository'" class="flex shrink-0 items-center gap-2 self-center">
              <span v-if="savedStart === w.id" class="text-[12.5px] text-running-text" data-testid="start-saved">Saved.</span>
              <span class="text-[12.5px] text-muted max-sm:hidden">Start threads with it</span>
              <Switch :model-value="w.startsThreads" :disabled="!s.canEdit" :aria-label="`Start threads with ${w.resource?.id ?? w.name}`" :title="s.canEdit ? undefined : 'Only a lead can change this'"
                data-testid="starts-threads" @update:model-value="(v: boolean) => setStart(w, v)" />
            </span>
            <span v-else-if="w.cantReach.length" class="pill warn shrink-0" data-testid="folder-cant-reach">{{ w.cantReach.length }} agent{{ w.cantReach.length === 1 ? '' : 's' }} can't reach it</span>
            <Button v-if="s.canEdit" variant="toolbar-icon-danger" size="toolbar" :aria-label="`Remove ${w.resource?.id ?? w.name}`" @click="removeFolder(w)"><X :size="14" /></Button>
          </div>
          <div v-if="picking" class="row" data-testid="repository-picker">
            <div class="mb-1.5 flex items-center gap-2 text-[13px] font-medium">From {{ possessive }} connections
              <Button variant="ghost" size="sm" class="ml-auto" @click="picking = false">Cancel</Button></div>
            <Spinner v-if="!available" />
            <template v-else>
              <p v-if="!available.repositories.length" class="m-0 text-[13px] text-muted">The company's connections reach no repositories yet.</p>
              <div v-for="r in available.repositories" :key="r.resource" class="flex items-center gap-2 border-t border-border py-1.5 text-[13px]" :data-available="r.resource">
                <GitBranch :size="14" class="shrink-0 text-muted" aria-hidden="true" /><b class="min-w-0 truncate font-medium">{{ r.resource }}</b>
                <span class="truncate text-xs text-muted">{{ r.connection }}{{ r.isPrivate ? ' · private' : '' }}</span>
                <span v-if="r.inProject" class="pill ml-auto">In the project</span>
                <Button v-else size="sm" variant="outline" class="ml-auto h-7" :data-testid="`pick-${r.name}`" @click="pick(r)"><Plus :size="13" />Add</Button>
              </div>
              <p v-for="e in available.errors" :key="e" class="m-0 mt-1 text-xs text-error-text">{{ e }}</p>
              <button type="button" class="mt-2 cursor-pointer border-0 bg-transparent p-0 text-[12.5px] text-accent-text hover:underline" data-testid="add-by-address" @click="picking = false; adding = true">Add one by its address, or a folder on a machine</button>
            </template>
          </div>
          <form v-if="adding" class="row flex flex-col gap-2" data-testid="folder-form" @submit.prevent="addFolder">
            <div class="flex gap-1.5">
              <Button type="button" size="sm" :variant="wsKind === 'repository' ? 'secondary' : 'ghost'" @click="wsKind = 'repository'"><GitBranch :size="14" />Repository</Button>
              <Button type="button" size="sm" :variant="wsKind === 'folder' ? 'secondary' : 'ghost'" @click="wsKind = 'folder'"><Folder :size="14" />Folder</Button>
            </div>
            <div class="grid grid-cols-[140px_1fr_160px] gap-2 max-sm:grid-cols-1">
              <Input v-model="wsName" placeholder="Name (app)" aria-label="Name" class="text-sm" />
              <template v-if="wsKind === 'repository'"><Input v-model="wsUrl" placeholder="git@github.com:lumen/checkout-app.git" aria-label="Repository" class="font-mono text-[12.5px]" /><Input v-model="wsBranch" aria-label="Branch" class="font-mono text-[12.5px]" /></template>
              <template v-else><Input v-model="wsPath" placeholder="/home/alex/shared/specs" aria-label="Folder" class="font-mono text-[12.5px]" /><Input v-model="wsHost" placeholder="build-01" aria-label="On" class="text-sm" /></template>
            </div>
            <div class="flex justify-end gap-2"><Button type="button" variant="outline" size="sm" @click="adding = false">Cancel</Button><Button type="submit" size="sm">Add</Button></div>
          </form>
          <div v-if="s.gitHosts?.length" class="row text-xs text-muted" data-testid="standing-foot">Any other repository the company's connections reach, an agent asks for when it needs it. A lead answering can add it here.</div>
        </div>

        <!-- tools (standing access for tools): teams from the company's tool connections -->
        <div v-if="tc && (tc.connections || tc.tools.length)" class="card" data-testid="project-tools">
          <div class="card-head flex-wrap"><h3>Tools</h3><span class="desc">From {{ possessive }} connections</span>
            <Button v-if="tc.canEdit && !toolPicking" variant="outline" size="sm" class="ml-auto" data-testid="add-tool" @click="addTool"><Plus :size="14" />Add from {{ possessive }} connections</Button>
            <span v-else-if="!tc.canEdit" class="pill ml-auto" data-testid="tools-lead-only">Only a lead can change these</span></div>
          <p v-if="!tc.tools.length && !toolPicking" class="row m-0 text-[13px] text-muted">No tools yet: agents here ask for any team they need.</p>
          <div v-for="t in tc.tools" :key="toolKey(t)" class="row flex items-start gap-3" data-testid="project-tool" :data-tool="`${t.kind}:${t.key ?? t.name}`">
            <span class="icon"><ListChecks :size="15" /></span>
            <div class="min-w-0 flex-1">
              <div class="flex flex-wrap items-center gap-1.5 text-[13.5px]"><b>{{ t.kindName }} · {{ t.name }} {{ t.noun }}</b><span class="pill acc" data-testid="tool-level">{{ t.writes ? 'Read and write' : 'Read' }}</span></div>
              <p v-if="t.accountWide" class="m-0 text-xs text-muted" data-testid="tool-says">{{ t.through }} · {{ t.says }} · agents read it without asking, as CoWork</p>
              <p v-else class="m-0 text-xs text-muted">{{ t.through }} · agents {{ t.writes ? 'read and write it' : 'read it' }} without asking, as CoWork</p>
            </div>
            <span v-if="t.accountWide" class="shrink-0 self-center text-[12.5px] text-muted" data-testid="writes-always-ask">Writes always ask</span>
            <span v-else class="flex shrink-0 items-center gap-2 self-center">
              <span v-if="savedTool === toolKey(t)" class="text-[12.5px] text-running-text" data-testid="tool-saved">Saved.</span>
              <span class="text-[12.5px] text-muted max-sm:hidden">Agents may write</span>
              <Switch :model-value="t.writes" :disabled="!tc.canEdit" :aria-label="`Agents may write to ${toolName(t)}`" :title="tc.canEdit ? undefined : 'Only a lead can change this'"
                data-testid="agents-may-write" @update:model-value="(v: boolean) => setWrites(t, v)" />
            </span>
            <Button v-if="tc.canEdit" variant="toolbar-icon-danger" size="toolbar" :aria-label="`Remove ${t.kindName} · ${t.name}`" @click="removeTool(t)"><X :size="14" /></Button>
          </div>
          <div v-if="toolPicking" class="row" data-testid="tool-picker">
            <div class="mb-1.5 flex items-center gap-2 text-[13px] font-medium">From {{ possessive }} connections
              <Button variant="ghost" size="sm" class="ml-auto" @click="toolPicking = false">Cancel</Button></div>
            <Spinner v-if="!availableTools" />
            <template v-else>
              <p v-if="!availableTools.tools.length" class="m-0 text-[13px] text-muted">The company's tool connections reach nothing yet.</p>
              <div v-for="t in availableTools.tools" :key="toolKey(t)" class="flex items-center gap-2 border-t border-border py-1.5 text-[13px]" :data-available-tool="t.key ?? t.name">
                <ListChecks :size="14" class="shrink-0 text-muted" aria-hidden="true" /><b class="shrink-0 font-medium">{{ t.accountWide ? 'Account-wide' : `${t.name} ${t.noun ?? ''}` }}</b>
                <span v-if="t.key" class="code">{{ t.key }}</span><span class="min-w-0 truncate text-xs text-muted" :title="t.says ?? undefined">{{ t.accountWide ? `${t.connection} · ${t.says}` : t.connection }}</span>
                <span v-if="t.inProject" class="pill ml-auto">In the project</span>
                <Button v-else size="sm" variant="outline" class="ml-auto h-7" :data-testid="`pick-tool-${t.key ?? t.name}`" @click="pickTool(t)"><Plus :size="13" />Add</Button>
              </div>
              <p v-for="e in availableTools.errors" :key="e" class="m-0 mt-1 text-xs text-error-text">{{ e }}</p>
            </template>
          </div>
          <div class="row text-xs text-muted" data-testid="tools-foot">{{ toolsFoot }}</div>
        </div>

        <!-- canvases -->
        <div v-if="cv" class="card" data-testid="project-canvases">
          <div class="card-head flex-wrap"><h3>Canvases</h3><span class="desc max-sm:order-last max-sm:basis-full">What agents can open beside a thread in this project</span>
            <span v-if="!cv.canChange" class="pill ml-auto" data-testid="canvases-lead-only">Only a lead can change these</span></div>
          <div v-for="k in cv.builtIn" :key="k.id" class="row flex items-start gap-3" :data-canvas-kind="k.id">
            <span class="icon"><component :is="BUILT_IN_ICONS[k.id] ?? FileText" :size="16" aria-hidden="true" /></span>
            <div class="min-w-0 flex-1"><div class="flex flex-wrap items-center gap-2 text-[13.5px]"><b class="font-semibold">{{ k.label }}</b><span class="kind-chip">{{ builtInChip(k) }}</span></div>
              <div class="text-[12.5px] text-muted">{{ k.summary }}</div></div>
            <span class="pill">Built in</span>
          </div>
          <div v-for="p in cv.packages" :key="p.id" class="row flex items-start gap-3" :data-canvas-kind="p.kind">
            <span class="icon"><CanvasKindIcon :icon="p.icon" /></span>
            <div class="min-w-0 flex-1"><div class="flex flex-wrap items-center gap-2 text-[13.5px]"><b class="font-semibold">{{ p.label }}</b><span class="kind-chip">{{ p.kind }}</span><span v-if="!p.shipsWithCoWork" class="pill acc">Custom</span></div>
              <div v-if="p.summary" class="text-[12.5px] text-muted">{{ p.summary }}</div>
              <div class="text-[12.5px] text-muted">{{ from(p) }}</div></div>
            <div class="flex items-center gap-2 self-center">
              <span v-if="savedKind === p.id" class="text-[12.5px] text-running-text" data-testid="canvas-saved">Saved.</span>
              <Switch :model-value="p.enabled" :disabled="!cv.canChange" :aria-label="`${p.label} in ${s.name}`" :title="cv.canChange ? undefined : 'Only a lead can change this'"
                :data-testid="`canvas-switch-${p.id}`" @update:model-value="choose(p, $event === true)" />
            </div>
          </div>
          <div class="row text-[12.5px] text-muted">Agents here see the kinds that are on through <span class="font-mono">cowork_canvas_kinds</span>. An admin installs packages in Canvas packages.</div>
        </div>

        <!-- library: the librarian role -->
        <div v-if="lib && holderLine" class="card" data-testid="project-library" :data-on="lib.on">
          <div class="card-head flex-wrap"><h3>Library</h3><span class="desc max-sm:order-last max-sm:basis-full">What {{ s.name }} knows, kept by its librarian</span>
            <span v-if="!lib.canChange" class="pill ml-auto" data-testid="library-lead-only">Only a lead can change this</span></div>
          <div class="row setrow">
            <span class="sl">Library</span>
            <span class="flex items-center gap-2">
              <span v-if="savedLib" class="text-[12.5px] text-running-text" data-testid="library-saved">Saved.</span>
              <Switch :model-value="lib.on" :disabled="!lib.canChange || !canTurnOn(lib)" :aria-label="`${s.name}'s library`" data-testid="library-switch"
                :title="!lib.canChange ? 'Only a lead can change this' : !canTurnOn(lib) ? 'Give the librarian role to a team agent first' : undefined"
                @update:model-value="changeLibrary({ on: $event === true })" />
              <span class="w-6">{{ lib.on ? 'On' : 'Off' }}</span>
            </span>
          </div>
          <div class="row setrow" data-testid="librarian-row" :data-state="holderLine.state">
            <span class="sl">Librarian</span>
            <span class="flex min-w-0 flex-wrap items-center justify-end gap-2">
              <span :class="holderLine.state === 'vacant' || holderLine.state === 'needs-setup' ? 'text-idle-text' : ''" data-testid="librarian-holder">{{ holderLine.text }}</span>
              <template v-if="lib.canChange && otherLibrarians(lib).length">
                <Select v-if="givingRole" @update:model-value="v => changeLibrary({ holderId: Number(v) })">
                  <SelectTrigger class="h-8 w-auto gap-1 text-[13px]" aria-label="Give the librarian role to" data-testid="librarian-pick"><SelectValue placeholder="Pick a team agent…" /></SelectTrigger>
                  <SelectContent><SelectItem v-for="a in otherLibrarians(lib)" :key="a.id" :value="String(a.id)" :data-agent="a.handle">@{{ a.handle }}<template v-if="a.builtIn"> (built in)</template></SelectItem></SelectContent>
                </Select>
                <Button v-else size="sm" variant="outline" data-testid="give-librarian-role" @click="givingRole = true">{{ lib.holder ? 'Give the role to another team agent' : 'Give librarian role' }}</Button>
              </template>
            </span>
          </div>
          <div class="row setrow">
            <span class="sl">Answers for the librarian</span>
            <span data-testid="librarian-answers">{{ answersFor(s.name, lib.leads) }}</span>
          </div>
          <div class="row text-[12.5px] text-muted" data-testid="library-foot">
            <template v-if="lib.on && lib.holder">Anyone in {{ s.name }} can mention @{{ lib.holder.handle }} in its channels.</template>
            <template v-else-if="lib.canChange && holderLine.state === 'needs-setup' && !otherLibrarians(lib).length">Or enable a team agent in {{ s.name }} under Agents, and give it the role.</template>
            <template v-else>Off: the librarian keeps nothing for {{ s.name }} yet.</template>
            <template v-if="lib.changedBy && lib.changedAt"> Last changed by {{ lib.changedBy }}, <RelativeTime :at="lib.changedAt" />.</template>
          </div>
        </div>

        <!-- people -->
        <div class="card" data-testid="project-people">
          <div class="card-head"><h3>People</h3><span class="desc">{{ s.people.length }}</span>
            <Select v-if="s.canEdit && others.length" :model-value="addPersonId" @update:model-value="addPerson">
              <SelectTrigger class="ml-auto h-8 w-auto gap-1 text-[13px]" aria-label="Add people" data-testid="project-add-person"><SelectValue placeholder="Add people…" /></SelectTrigger>
              <SelectContent><SelectItem v-for="m in others" :key="m.id" :value="String(m.id)">{{ m.displayName }} (@{{ m.handle }})</SelectItem></SelectContent>
            </Select>
          </div>
          <div class="row flex flex-wrap gap-1.5">
            <span v-for="p in s.people" :key="p.id" class="flex items-center gap-1.5 rounded-full border border-border py-0.5 pr-2 pl-1 text-[13px]" data-testid="person-chip" :data-person="memberById(p.id)?.handle" :data-role="p.role">
              <MemberAvatar :member="memberById(p.id)" size="xs" />{{ memberById(p.id)?.displayName }}<span class="text-xs text-muted">{{ p.role === 'member' ? 'contributor' : p.role }}</span>
              <button v-if="s.canEdit && p.id !== store.meId" type="button" class="grid size-4 place-items-center rounded-full text-muted hover:bg-text/10" :aria-label="`Remove ${memberById(p.id)?.displayName}`" @click="removePerson(p.id)"><X :size="11" /></button>
            </span>
          </div>
        </div>

        <!-- agents -->
        <div class="card" data-testid="project-agents">
          <div class="card-head"><h3>Agents</h3><span class="desc">Who works here, where, and who answers for them</span>
            <Button v-if="s.canEdit" variant="outline" size="sm" class="ml-auto" data-testid="add-agent" @click="openModal('add-agent-to-project', { projectId: s.id })"><Plus :size="14" />Add an agent</Button></div>
          <p v-if="!s.agents.length" class="row text-[13px] text-muted">No agents yet. Add one to see what it may do here before it joins.</p>
          <div v-else class="overflow-x-auto">
            <table class="w-full border-collapse text-[13px]">
              <thead><tr class="text-left text-xs text-muted"><th>Agent</th><th>Runs</th><th>Takes work from</th><th>Asks</th><th>Sandbox</th><th /></tr></thead>
              <tbody>
                <tr v-for="a in s.agents" :key="a.id" :data-agent-row="a.handle">
                  <td><span class="flex items-center gap-2"><MemberAvatar :member="memberById(a.id)" size="xs" status /><b class="font-medium">{{ a.handle }}</b><span class="text-xs text-muted">{{ a.placement === 'pool' ? 'team agent' : `${a.ownerName}'s` }}</span></span></td>
                  <td><span class="flex items-center gap-1.5" data-testid="agent-runs"><StatusDot :state="a.online ? 'online' : 'offline'" />{{ a.placement === 'pool' ? `${a.pools?.length ? a.pools.join(', ') : 'a pool'}, a sandbox per thread` : a.runnerHost ? `on ${a.runnerHost}` : 'not connected yet' }}</span></td>
                  <td>
                    <Select v-if="a.canChange" :model-value="a.takesWorkFrom" @update:model-value="setGrant(a.id, $event)">
                      <SelectTrigger class="h-7 w-auto gap-1 text-[13px]" :aria-label="`${a.handle} takes work from`" :data-testid="`grant-${a.handle}`"><SelectValue /></SelectTrigger>
                      <SelectContent><SelectItem value="members" data-grant="members">Anyone in the project</SelectItem><SelectItem value="owner" data-grant="owner">Only {{ a.ownerName }}</SelectItem></SelectContent>
                    </Select>
                    <span v-else>{{ a.takesWorkFrom === 'owner' ? `Only ${a.ownerName}` : 'Anyone in the project' }}</span>
                  </td>
                  <td>{{ a.placement === 'pool' ? `Whoever started the thread, then ${leadNames || 'a lead'}` : a.ownerName }}</td>
                  <td><span class="pill" :class="!a.sandboxed && 'warn'" data-testid="sandbox-pill"><ShieldAlert v-if="!a.sandboxed" :size="11" />{{ a.sandboxed ? 'sandboxed' : 'unsandboxed' }}</span></td>
                  <td class="text-right"><Button v-if="a.canChange" variant="toolbar-icon-danger" size="toolbar" :aria-label="`Take ${a.handle} out`" @click="removeAgent(a)"><X :size="14" /></Button></td>
                </tr>
              </tbody>
            </table>
          </div>
        </div>

        <!-- sandboxes: the network list and the setup command -->
        <div class="card" data-testid="project-sandboxes">
          <div class="card-head"><h3>Sandboxes</h3><span class="desc">For team agents: what a thread's sandbox may reach, and what runs in it first</span></div>
          <div class="row">
            <div class="mb-1 text-[13px] font-medium">Network for sandboxes</div>
            <p class="m-0 mb-2 text-xs text-muted">A sandbox has no network of its own. It reaches the server and its model gateway, these hosts, and anything someone allows when it asks.</p>
            <div class="flex flex-wrap items-center gap-1.5" data-testid="network-list">
              <span v-for="h in s.locked.network" :key="h" class="inline-flex items-center gap-1 rounded-[5px] border border-border bg-card-bg px-1.5 font-mono text-[12px]" :data-host="h">{{ h }}
                <button v-if="s.canEdit" type="button" class="text-muted hover:text-error-text" :aria-label="`Remove ${h}`" @click="setHosts(s.locked.network.filter(x => x !== h))"><X :size="11" /></button></span>
              <span class="inline-flex items-center gap-1 rounded-[5px] border border-dashed border-border px-1.5 font-mono text-[12px] text-muted">server, model gateway</span>
              <form v-if="s.canEdit" class="flex items-center gap-1" @submit.prevent="addHost"><Input v-model="newHost" name="networkHost" placeholder="registry.npmjs.org" class="h-7 w-48 font-mono text-[12px]" /><Button size="sm" variant="outline" type="submit" data-testid="add-host"><Plus :size="13" />Add</Button></form>
            </div>
            <p v-if="s.gitHosts?.length" class="m-0 mt-2 text-xs text-muted" data-testid="network-git-note">{{ s.gitHosts.join(', ') }} {{ s.gitHosts.length === 1 ? "isn't" : "aren't" }} needed here: repositories go through CoWork, with access per repository.</p>
          </div>
          <div class="row border-t border-border">
            <div class="mb-1 text-[13px] font-medium">Setup command</div>
            <p class="m-0 mb-2 text-xs text-muted">Runs once in each thread's sandbox, in the repository, before the first prompt. Its output shows in the thread; what it installs stays in the thread's volume.</p>
            <form class="flex items-center gap-2" @submit.prevent="saveSetup"><Input v-model="setup" name="setupCommand" :disabled="!s.canEdit" placeholder="sh scripts/agent-setup.sh" class="h-8 font-mono text-[12.5px]" />
              <Button v-if="s.canEdit" size="sm" variant="outline" type="submit" data-testid="save-setup">Save</Button><span v-if="savedWhat === 'setup'" class="text-[13px] text-running-text" data-testid="setup-saved">Saved.</span></form>
          </div>
        </div>

        <!-- budget for team agents -->
        <div class="card" data-testid="project-budget">
          <div class="card-head"><h3>Budget</h3><span class="desc">{{ s.locked.budget.month }}</span><span class="ml-auto font-mono text-[13px] tabular-nums" data-testid="budget-used">{{ meter?.label }}</span></div>
          <div class="row">
            <div class="flex h-2.5 overflow-hidden rounded-full bg-text/8" role="img" :aria-label="meter?.label"><i v-for="(p, i) in meter?.parts ?? []" :key="p.handle" class="block h-full" :style="{ width: p.pct + '%', background: ['var(--accent)', 'var(--running)', 'var(--idle)'][i % 3] }" /></div>
            <div class="mt-2 flex flex-wrap gap-x-4 gap-y-1 text-xs text-muted">
              <span v-for="(p, i) in meter?.parts ?? []" :key="p.handle" class="flex items-center gap-1.5"><i class="inline-block size-2 rounded-full" :style="{ background: ['var(--accent)', 'var(--running)', 'var(--idle)'][i % 3] }" />{{ p.handle }} {{ p.text }}</span>
              <span>Personal agents use their owners' own access: not counted.</span>
            </div>
            <form class="mt-3 grid grid-cols-[repeat(auto-fit,minmax(150px,1fr))] gap-2" @submit.prevent="saveBudget">
              <label class="text-xs text-muted">A month, tokens<Input v-model="caps.monthTokens" name="monthTokens" :disabled="!s.canEdit" placeholder="no cap" class="mt-1 h-8 font-mono text-[12.5px]" /></label>
              <label class="text-xs text-muted">A month, dollars<Input v-model="caps.monthUsd" name="monthUsd" :disabled="!s.canEdit" placeholder="no cap" class="mt-1 h-8 font-mono text-[12.5px]" /></label>
              <label class="text-xs text-muted">A thread at most, tokens<Input v-model="caps.threadTokens" name="threadTokens" :disabled="!s.canEdit" placeholder="no cap" class="mt-1 h-8 font-mono text-[12.5px]" /></label>
              <label class="text-xs text-muted">A thread at most, dollars<Input v-model="caps.threadUsd" name="threadUsd" :disabled="!s.canEdit" placeholder="no cap" class="mt-1 h-8 font-mono text-[12.5px]" /></label>
              <div class="col-span-full flex items-center gap-3">
                <span class="text-xs text-muted">{{ s.locked.budget.costReported ? 'The provider reports cost, so both kinds of cap apply.' : 'The model provider reports no cost (GitHub Copilot doesn\'t), so the token caps are what hold.' }} At a cap the gateway stops the thread and says why; a lead can raise it.</span>
                <span v-if="savedWhat === 'budget'" class="ml-auto text-[13px] text-running-text" data-testid="budget-saved">Saved.</span>
                <Button v-if="s.canEdit" size="sm" variant="outline" type="submit" :class="savedWhat !== 'budget' && 'ml-auto'" data-testid="save-budget">Save budget</Button>
              </div>
            </form>
          </div>
        </div>

        <!-- rules -->
        <div class="card" data-testid="project-rules">
          <div class="card-head"><h3>Rules</h3><span class="desc">The same wherever its agents run</span></div>
          <ul class="row m-0 flex list-none flex-col gap-1.5 text-[13px]">
            <li v-for="(r, i) in s.rules" :key="i" class="flex gap-2" data-testid="rule"><span class="mt-[7px] size-1.5 shrink-0 rounded-full bg-muted" /><span><template v-for="(p, j) in parts(r)" :key="j"><code v-if="p.code" class="code">{{ p.text }}</code><template v-else>{{ p.text }}</template></template></span></li>
          </ul>
        </div>

        <!-- channels -->
        <div class="card" data-testid="project-channels">
          <div class="card-head"><h3>Channels</h3><span class="desc">Its members see the public ones</span>
            <Button variant="outline" size="sm" class="ml-auto" @click="openModal('create-channel', { projectId: s.id })"><Plus :size="14" />Create a channel</Button></div>
          <div class="row flex flex-wrap gap-x-4 gap-y-1 text-[13.5px]">
            <span v-for="c in s.channels" :key="c.id" class="flex items-center gap-1"><Volume2 v-if="c.kind === 'voice'" :size="14" class="text-muted" /><Lock v-else-if="c.isPrivate" :size="14" class="text-muted" /><Hash v-else :size="14" class="text-muted" />{{ c.name }}</span>
          </div>
        </div>
      </div>
    </div>
  </section>
</template>
<style scoped>
.card { border: 1px solid var(--border); border-radius: var(--radius-panel); background: var(--panel-bg); overflow: hidden; }
.card-head { display: flex; align-items: center; gap: 10px; padding: 10px 14px; border-bottom: 1px solid var(--border); }
.card-head h3 { margin: 0; font-size: 14px; font-weight: 600; }
.card-head .desc { font-size: 12.5px; color: var(--muted); }
.row { padding: 10px 14px; }
.row + .row { border-top: 1px solid var(--border); }
.icon { display: grid; place-items: center; width: 30px; height: 30px; border: 1px solid var(--border); border-radius: var(--radius-btn); color: var(--muted); flex-shrink: 0; }
.code { font-family: var(--font-mono-stack); font-size: 12px; padding: 0 4px; border: 1px solid var(--border); border-radius: 4px; background: var(--card-bg); }
.pill { display: inline-flex; align-items: center; gap: 4px; padding: 1px 8px; border-radius: 999px; font-size: 11.5px; font-weight: 500; color: var(--muted); background: color-mix(in srgb, var(--text) 6%, transparent); white-space: nowrap; }
.pill.acc { color: var(--accent-text); background: var(--accent-dim); }
.pill.warn { color: var(--idle-text); background: color-mix(in srgb, var(--idle) 14%, transparent); }
.setrow { display: flex; justify-content: space-between; align-items: center; gap: 6px 12px; flex-wrap: wrap; font-size: 13.5px; }
.setrow .sl { color: var(--muted); }
table th { padding: 8px 14px; font-weight: 500; border-bottom: 1px solid var(--border); }
table td { padding: 8px 14px; border-bottom: 1px solid var(--border); vertical-align: middle; }
table tr:last-child td { border-bottom: 0; }
</style>
