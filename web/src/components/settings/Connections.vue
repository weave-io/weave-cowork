<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { Check, Folder, GitBranch, Globe, Info, ListChecks, MoreHorizontal, Plus, Puzzle, Shield, Trash2, ArrowLeft } from 'lucide-vue-next'
import { get, put, del, ApiError } from '../../api'
import { store, closeModal } from '../../store'
import { confirmAction } from '@/components/ui/confirm'
import { formatDate } from '@/lib/format'
import AppDialog from '../AppDialog.vue'
import CanvasKindIcon from '../canvas/CanvasKindIcon.vue'
import ConnectionPackagesTab from './ConnectionPackagesTab.vue'
import Field from '../FormField.vue'
import { Button } from '@/components/ui/button'
import { EmptyState } from '@/components/ui/empty-state'
import { ErrorNote } from '@/components/ui/error-note'
import { Spinner } from '@/components/ui/spinner'
import { Textarea } from '@/components/ui/textarea'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'

// Connections (admins): the company's accounts in outside services, each added once and connected as the company, never through one person's
// login. Connect a service lists the kinds this server has, by group (repository hosts, and tools from connection packages); a kind is
// set up once with its app's details, then each install is a connection. Agents act through a connection as CoWork and never see its secret.
// The Packages tab lists the connection packages, which teach CoWork new services (ConnectionPackagesTab).
interface Kind { id: string; name: string; group: string; description: string; icon: string | null; setUp: boolean; setupNote: string; fields: { id: string; label: string; hint: string; secret: boolean; multiline: boolean }[] }
interface Dialog {
  kinds: Kind[]
  connections: { id: number; kind: string; kindName: string; group: string | null; icon: string | null; summary: string | null; noun: string | null; account: string; addedBy: string | null; addedAt: number; reaches: number | null; error: string | null }[]
  projects: { id: number; name: string; resources: string[] }[]
  callbackUrl: string
}
const props = defineProps<{ justAdded?: string | null; error?: string | null }>()
const d = ref<Dialog | null>(null), error = ref(props.error ?? ''), busy = ref(false)
// what the dialog shows: the company's connections, the kinds to connect, or a kind's app to set up first
const step = ref<'list' | 'pick' | 'setup'>('list'), tab = ref<'connections' | 'packages'>('connections')
const setting = ref<Kind | null>(null), values = ref<Record<string, string>>({})
async function load() { try { d.value = await get('/connections') } catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' } }
onMounted(load)

const company = computed(() => store.serverName || 'The company')
// a kind's icon is its group's: no service's name in the web app
const icon = (group: string | null | undefined) => group === 'repository-host' ? GitBranch : group === 'tool' ? ListChecks : Globe
const groups = computed(() => [
  { id: 'repository-host', label: 'Repository hosts' },
  { id: 'tool', label: 'Tools, from connection packages' },
].map(g => ({ ...g, kinds: d.value?.kinds.filter(k => k.group === g.id) ?? [] })))
function toPackages() { step.value = 'list'; tab.value = 'packages'; error.value = '' }
async function installed() { await load() }
const reach = (c: Dialog['connections'][number]) => c.error ? `Couldn't ask ${c.kindName}: ${c.error}` : `${c.summary ?? c.account} · reaches ${c.reaches} ${c.noun ?? ''}`.trimEnd()
const groupOf = (kind: string) => d.value?.kinds.find(k => k.id === kind)?.group
// what to do in the service first, with the connect callback's address marked as code
const note = (k: Kind) => k.setupNote.split('{callback}').map((text, i) => ({ text, callback: i > 0 }))

// a kind already set up goes straight to its connect page; one that isn't asks for its app's details first
function pick(k: Kind) {
  error.value = ''
  if (k.setUp) { connect(k); return }
  setting.value = k; values.value = Object.fromEntries(k.fields.map(f => [f.id, ''])); step.value = 'setup'
}
function connect(k: Kind) { window.location.assign(`/api/connections/${k.id}/authorize`) }
async function saveAndConnect() {
  const k = setting.value; if (!k) return
  error.value = ''; busy.value = true
  try {
    await put(`/connections/kinds/${k.id}`, { settings: Object.fromEntries(k.fields.filter(f => !f.secret).map(f => [f.id, values.value[f.id]])), secret: k.fields.find(f => f.secret) ? values.value[k.fields.find(f => f.secret)!.id] : null })
    connect(k)
  } catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.'; busy.value = false }
}
async function disconnect(c: Dialog['connections'][number]) {
  await confirmAction({
    title: `Disconnect ${c.kindName} · ${c.account}?`, destructive: true, confirmLabel: 'Disconnect', busyLabel: 'Disconnecting…', errorMessage: `Couldn't disconnect ${c.kindName}.`,
    body: `Agents can't reach anything through it any more, and access through it ends. To remove CoWork's app from ${c.account} too, uninstall it on ${c.kindName}.`,
    run: async () => { await del(`/connections/${c.id}`); await load() },
  })
}
const title = computed(() => step.value === 'list' ? 'Connections' : step.value === 'pick' ? 'Connect a service' : `Set up ${setting.value?.name}`)
const description = computed(() => step.value === 'list' ? `${company.value}' accounts in outside services, and the packages that teach CoWork new ones.`
  : step.value === 'pick' ? "The company's account in a service. Leads then pick what each project gets from it." : `CoWork connects to ${setting.value?.name} as an app the company makes once.`)
</script>
<template>
  <AppDialog :title="title" :description="description" wide @close="closeModal">
    <Spinner v-if="!d && !error" />
    <div v-if="d && step === 'list'" class="tabs" role="tablist" aria-label="Connections or packages">
      <button type="button" role="tab" :aria-selected="tab === 'connections'" data-testid="tab-connections" @click="tab = 'connections'">Connections</button>
      <button type="button" role="tab" :aria-selected="tab === 'packages'" data-testid="tab-packages" @click="tab = 'packages'">Packages</button>
    </div>
    <ConnectionPackagesTab v-if="d && step === 'list' && tab === 'packages'" @installed="installed" />
    <template v-if="d && step === 'list' && tab === 'connections'">
      <p v-if="justAdded" class="okline" data-testid="connection-added"><Check :size="15" class="mt-[2px] shrink-0 text-running-text" aria-hidden="true" /><span><b>{{ justAdded }} is connected.</b> <span>Leads can now give their projects parts of it.</span></span></p>
      <div class="mb-1 flex items-center gap-2">
        <h3 class="m-0 text-[11px] font-semibold tracking-[0.05em] text-muted uppercase">{{ company }}' — {{ d.connections.length }}</h3>
        <Button size="sm" variant="outline" class="ml-auto" data-testid="connect-a-service" @click="step = 'pick'; error = ''"><Plus :size="14" />Connect a service</Button>
      </div>
      <EmptyState v-if="!d.connections.length" compact bordered title="No connections yet" description="Connect the company's repository host and tools, so agents can ask for what they need and act through CoWork." />
      <ul class="conns" data-testid="connections">
        <li v-for="c in d.connections" :key="c.id" :data-connection="`${c.kind}:${c.account}`">
          <span class="icon"><CanvasKindIcon v-if="c.icon" :icon="c.icon" :size="15" /><component :is="icon(c.group ?? groupOf(c.kind))" v-else :size="15" /></span>
          <div class="min-w-0 flex-1">
            <div class="text-[13.5px]"><b class="font-semibold">{{ c.kindName }} · {{ c.account }}</b><span v-if="justAdded === c.kindName && c === d.connections[d.connections.length - 1]" class="new">New</span></div>
            <div class="l2" :class="c.error && 'text-error-text'" data-testid="connection-reach">{{ reach(c) }}</div>
            <div class="l2">Connected by {{ c.addedBy ?? 'an admin' }} on {{ formatDate(c.addedAt) }}</div>
          </div>
          <DropdownMenu>
            <DropdownMenuTrigger as-child><Button variant="toolbar-icon" size="toolbar" :aria-label="`More for ${c.kindName} · ${c.account}`"><MoreHorizontal :size="15" /></Button></DropdownMenuTrigger>
            <DropdownMenuContent align="end"><DropdownMenuItem data-testid="disconnect" @select="disconnect(c)"><Trash2 />Disconnect…</DropdownMenuItem></DropdownMenuContent>
          </DropdownMenu>
        </li>
      </ul>
      <template v-if="d.projects.length">
        <h3 class="mt-4 mb-1 text-[11px] font-semibold tracking-[0.05em] text-muted uppercase">Used by projects</h3>
        <ul class="conns" data-testid="connections-projects">
          <li v-for="p in d.projects" :key="p.id"><span class="icon"><Folder :size="15" /></span>
            <div class="min-w-0 flex-1"><b class="text-[13.5px] font-semibold">{{ p.name }}</b><div class="l2">{{ p.resources.join(' · ') }}</div></div></li>
        </ul>
      </template>
      <p class="note-line"><Shield :size="14" class="shrink-0" aria-hidden="true" /><span>The secrets stay on this server, encrypted. A sandbox gets nothing: CoWork adds a short-lived token for one repository or tool as each request leaves, and only for what the task was allowed.</span></p>
    </template>

    <template v-if="d && step === 'pick'">
      <template v-for="g in groups" :key="g.id">
        <h3 class="mb-1.5 text-[11px] font-semibold tracking-[0.05em] text-muted uppercase" :class="g.id === groups[0].id ? 'mt-0' : 'mt-4'">{{ g.label }}</h3>
        <div class="kinds" :data-group="g.id">
          <button v-for="k in g.kinds" :key="k.id" type="button" class="kindbtn" :data-kind="k.id" @click="pick(k)"><span class="icon"><CanvasKindIcon v-if="k.icon" :icon="k.icon" :size="15" /><component :is="icon(k.group)" v-else :size="15" /></span><span><b>{{ k.name }}</b><span class="s">{{ k.description }}</span></span></button>
          <button v-if="g.id === 'repository-host'" type="button" class="kindbtn" disabled><span class="icon"><Globe :size="15" /></span><span><b>Another host</b><span class="s">GitLab, Azure DevOps … later</span></span></button>
        </div>
      </template>
      <button type="button" class="kindbtn mt-2 w-full" data-testid="another-service" @click="toPackages"><span class="icon"><Puzzle :size="15" /></span><span><b>Another service</b><span class="s">Install its connection package first</span></span></button>
      <p class="note-line"><Info :size="14" class="shrink-0" aria-hidden="true" /><span>Each service is connected as the company, never through one person's login, so nothing breaks when someone leaves. Its secret stays on this server.</span></p>
    </template>

    <form v-if="d && step === 'setup' && setting" data-testid="kind-setup" @submit.prevent="saveAndConnect">
      <p class="mt-0 mb-3 text-[13px] text-muted" data-testid="kind-setup-note"><template v-for="(p, i) in note(setting)" :key="i"><code v-if="p.callback"
        class="rounded-[4px] border border-border bg-card-bg px-1 font-mono text-[12px] break-all" data-testid="callback-url">{{ d.callbackUrl }}</code>{{ p.text }}</template></p>
      <template v-for="f in setting.fields" :key="f.id">
        <div v-if="f.multiline" class="mb-3">
          <label :for="`kind-${f.id}`" class="mb-1 block text-xs font-medium text-muted">{{ f.label }}</label>
          <Textarea :id="`kind-${f.id}`" v-model="values[f.id]" :name="f.id" rows="5" placeholder="-----BEGIN RSA PRIVATE KEY-----" class="max-h-40 resize-y font-mono text-[12px]" />
          <p class="m-0 mt-1 text-xs text-muted">{{ f.hint }}</p>
        </div>
        <Field v-else v-model="values[f.id]" :name="f.id" :label="f.label" :hint="f.hint" :type="f.secret ? 'password' : 'text'" autocomplete="off" mono />
      </template>
    </form>

    <ErrorNote v-if="error" :message="error" class="mt-3" data-testid="connections-error" />
    <template v-if="step !== 'list'" #footer>
      <Button variant="outline" class="mr-auto" @click="step = step === 'setup' ? 'pick' : 'list'; error = ''"><ArrowLeft :size="14" />Back</Button>
      <Button v-if="step === 'setup'" data-testid="save-and-install" :disabled="busy || setting?.fields.some(f => !values[f.id]?.trim())" @click="saveAndConnect">Save and install on {{ setting?.name }}</Button>
    </template>
  </AppDialog>
</template>
<style scoped>
.tabs { display: flex; gap: 2px; margin: -6px 0 14px; border-bottom: 1px solid var(--border); }
.tabs button { border: 0; background: none; padding: 6px 10px 8px; margin-bottom: -1px; font-size: 13px; color: var(--muted); cursor: pointer; border-bottom: 2px solid transparent; }
.tabs button:hover { color: var(--text); }
.tabs button[aria-selected="true"] { color: var(--text); font-weight: 500; border-bottom-color: var(--accent); }
.icon { display: grid; place-items: center; width: 30px; height: 30px; border: 1px solid var(--border); border-radius: var(--radius-btn); color: var(--muted); flex-shrink: 0; }
.conns { list-style: none; margin: 0; padding: 0; }
.conns li { display: flex; align-items: flex-start; gap: 12px; padding: 10px 0; border-bottom: 1px solid var(--border); }
.l2 { font-size: 12.5px; color: var(--muted); margin-top: 2px; }
.new { margin-left: 8px; display: inline-flex; padding: 0 8px; border-radius: 999px; font-size: 11.5px; font-weight: 500; color: var(--accent-text); background: var(--accent-dim); }
.okline { display: flex; align-items: flex-start; gap: 8px; font-size: 13px; margin: 0 0 10px; padding: 8px 10px; border-radius: 8px; background: color-mix(in srgb, var(--running) 9%, transparent); }
.okline b { font-weight: 600; }
.okline span span { color: var(--muted); }
.note-line { font-size: 12.5px; color: var(--muted); display: flex; gap: 8px; align-items: flex-start; margin: 12px 0 0; }
.note-line svg { margin-top: 2px; }
.kinds { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 8px; }
.kindbtn { display: flex; align-items: center; gap: 10px; text-align: left; padding: 10px 12px; border: 1px solid var(--border-strong); border-radius: var(--radius-card); background: var(--card-bg); color: var(--text); cursor: pointer; }
.kindbtn:hover:not(:disabled) { border-color: color-mix(in srgb, var(--accent) 55%, var(--border)); }
.kindbtn:disabled { cursor: default; opacity: .6; }
.kindbtn b { display: block; font-size: 13.5px; font-weight: 600; }
.kindbtn .s { font-size: 12px; color: var(--muted); }
@media (max-width: 640px) { .kinds { grid-template-columns: minmax(0, 1fr); } }
</style>
