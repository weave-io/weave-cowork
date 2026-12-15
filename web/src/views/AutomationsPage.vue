<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { ChevronRight, Hash, Lock, Menu, Plus, TriangleAlert, Zap } from 'lucide-vue-next'
import { get, post, put, ApiError } from '../api'
import { Input } from '@/components/ui/input'
import { store } from '../store'
import { isPhone, navOpen } from '../layout'
import { sentence, type AutomationView } from '../automations'
import { formatTime } from '@/lib/format'
import { Button } from '@/components/ui/button'
import { Switch } from '@/components/ui/switch'
import { Spinner } from '@/components/ui/spinner'
import { ErrorNote } from '@/components/ui/error-note'
import AutomationBuilder from '../components/automations/AutomationBuilder.vue'
import AutomationRuns from '../components/automations/AutomationRuns.vue'
import AutomationRun from '../components/automations/AutomationRun.vue'

// A project's automations (Automations): work that starts without a mention. Everyone in the project sees each one, in one sentence, and its
// runs; only the project's leads add, change and turn them on (decided 15 December 2026). /p/:id/automations is the list, …/new and …/:aid the
// builder.
const props = defineProps<{ projectId: number; automation: string | null; runs?: boolean; run?: number | null }>()
const router = useRouter()
const project = computed(() => store.projects.find(p => p.id === props.projectId) ?? null)
const list = ref<{ canManage: boolean; leads: string[]; automations: AutomationView[] } | null>(null)
const error = ref(''), notFound = ref(false)
const filter = ref<'all' | 'on' | 'off' | 'needs'>('all')
// what needs someone: paused, a draft waiting for a lead, a failed run this week
const needs = (a: AutomationView) => a.state === 'paused' || a.state === 'draft' || a.failedRuns > 0

async function load() {
  try { list.value = await get(`/projects/${props.projectId}/automations`); notFound.value = false }
  catch (e) { if (e instanceof ApiError && e.status === 404) notFound.value = true; else error.value = e instanceof ApiError ? e.message : 'Try again.' }
}
onMounted(load)
const hosts = ref<{ hosts: string[]; canManage: boolean }>({ hosts: [], canManage: false })
const editingHosts = ref(false), hostsText = ref('')
onMounted(async () => { try { hosts.value = await get('/automations/allowed-hosts') } catch { /* stays empty */ } })
async function saveHosts() {
  error.value = ''
  try { await put('/automations/allowed-hosts', { hosts: hostsText.value.split(/[\s,]+/).filter(Boolean) }); hosts.value = await get('/automations/allowed-hosts'); editingHosts.value = false }
  catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' }
}
// someone else saved or turned one on: the list follows (the bootstrap changes for everyone)
watch(() => store.automations.map(a => `${a.id}:${a.state}:${a.displayName}`).join(), () => { if (props.automation == null) load() })

const shown = computed(() => (list.value?.automations ?? []).filter(a => filter.value === 'all' || (filter.value === 'needs' ? needs(a) : a.state === filter.value)))
const count = (f: 'on' | 'off' | 'needs') => (list.value?.automations ?? []).filter(a => f === 'needs' ? needs(a) : a.state === f).length
const leadsLine = computed(() => list.value?.leads.join(', ') ?? '')

async function toggle(a: AutomationView, on: boolean) {
  error.value = ''
  try { await post(`/projects/${props.projectId}/automations/${a.id}/${on ? 'on' : 'off'}`); await load() }
  catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' }
}
const open = (id: number | 'new') => router.push(`/p/${props.projectId}/automations/${id}`)
const lastLine = (a: AutomationView) => a.state === 'paused' && a.pausedAt ? `Paused since ${new Date(a.pausedAt).toLocaleDateString([], { day: 'numeric', month: 'short' })}` : [a.runsThisWeek === 1 ? '1 run this week' : a.runsThisWeek ? `${a.runsThisWeek} runs this week` : 'No runs this week', a.lastRunAt ? `last ${formatTime(a.lastRunAt)}` : ''].filter(Boolean).join(' · ')
</script>

<template>
  <section class="flex min-h-0 min-w-0 flex-col" aria-label="Automations" data-testid="automations-page">
    <AutomationRun v-if="automation != null && automation !== 'new' && run != null" :project-id="projectId" :automation-id="Number(automation)" :n="run" />
    <AutomationRuns v-else-if="automation != null && automation !== 'new' && runs" :project-id="projectId" :automation-id="Number(automation)" />
    <AutomationBuilder v-else-if="automation != null" :project-id="projectId" :automation-id="automation === 'new' ? null : Number(automation)" />
    <template v-else>
      <header class="flex h-[52px] shrink-0 items-center gap-2 border-b border-border px-3 sm:px-4">
        <Button v-if="isPhone" variant="toolbar-icon" size="toolbar-lg" aria-label="Open menu" @click="navOpen = true"><Menu :size="18" /></Button>
        <span class="truncate text-[13.5px] text-muted max-sm:hidden">{{ project?.name }}</span><ChevronRight :size="14" class="shrink-0 text-muted max-sm:hidden" aria-hidden="true" />
        <Zap :size="15" class="shrink-0 text-muted" aria-hidden="true" /><h2 class="m-0 text-[14px] font-medium whitespace-nowrap">Automations</h2>
        <Button v-if="list?.canManage" size="sm" class="ml-auto" data-testid="new-automation" @click="open('new')"><Plus :size="14" />New automation</Button>
      </header>
      <div class="thin-scrollbar min-h-0 flex-1 overflow-auto px-3 py-5 sm:px-6">
        <p v-if="notFound" class="text-[13px] text-muted">This project doesn't exist, or you aren't in it.</p>
        <Spinner v-else-if="!list" />
        <div v-else class="mx-auto flex max-w-[1000px] flex-col">
          <h1 class="m-0 text-[17px] font-semibold">Automations in {{ project?.name }}</h1>
          <p class="mt-1 mb-4 text-[13.5px] text-muted">Work that starts without a mention. Each one runs for a person, who answers its agents' asks.</p>
          <div v-if="!list.canManage" class="note" data-testid="automations-read-only"><Lock :size="15" class="mt-0.5 shrink-0" aria-hidden="true" />
            <span><b>Only leads of {{ project?.name }} ({{ leadsLine }}) can add, change or turn on automations.</b> You can see each one and its runs. To get a new one, ask a lead.</span></div>
          <ErrorNote v-if="error" :message="error" class="mb-3" />

          <template v-if="list.automations.length">
            <div class="mb-3 flex gap-1.5" role="tablist" aria-label="Show">
              <button v-for="f in (['all', 'on', 'off', 'needs'] as const)" :key="f" type="button" role="tab" class="tab" :aria-selected="filter === f" :data-filter="f" @click="filter = f">
                {{ f === 'all' ? 'All' : f === 'on' ? 'On' : f === 'off' ? 'Off' : 'Needs someone' }} {{ f === 'all' ? list.automations.length : count(f) }}</button>
            </div>
            <div class="alist" data-testid="automation-list">
              <div v-for="a in shown" :key="a.id" class="arow" :data-automation="a.name" :data-state="a.state">
                <button type="button" class="ic" :aria-label="`Open ${a.name}`" @click="open(a.id)"><Zap :size="15" aria-hidden="true" /></button>
                <div class="min-w-0 flex-1">
                  <div class="flex flex-wrap items-center gap-2"><button type="button" class="name" data-testid="automation-name" @click="open(a.id)">{{ a.name }}</button>
                    <span class="pill" :class="a.state" data-testid="automation-state">{{ a.state }}</span></div>
                  <div class="text-[13px] text-muted" data-testid="automation-sentence">{{ sentence(a) }}</div>
                  <div v-if="a.state === 'paused'" class="mt-0.5 flex items-center gap-1 text-[12.5px] text-idle-text" data-testid="automation-paused"><TriangleAlert :size="13" aria-hidden="true" />Paused: {{ a.pausedWhy }}<template v-if="a.pausedAt"> (since {{ new Date(a.pausedAt).toLocaleDateString([], { day: 'numeric', month: 'short' }) }})</template></div>
                  <div v-if="a.state === 'draft'" class="mt-0.5 flex items-center gap-1 text-[12.5px] text-idle-text" data-testid="automation-draft"><TriangleAlert :size="13" aria-hidden="true" />Drafted by {{ a.draftedBy ?? 'an agent' }}; a lead turns it on</div>
                  <div v-if="a.failedRuns" class="mt-0.5 flex items-center gap-1 text-[12.5px] text-idle-text" data-testid="automation-failed"><TriangleAlert :size="13" aria-hidden="true" />{{ a.failedRuns === 1 ? '1 failed run' : `${a.failedRuns} failed runs` }} this week</div>
                </div>
                <div class="shrink-0 text-right text-[12px] text-muted max-sm:hidden"><RouterLink :to="`/p/${projectId}/automations/${a.id}/runs`" class="block text-muted hover:text-text" data-testid="automation-runs-link">{{ lastLine(a) }}</RouterLink><div>by {{ a.madeByName }}</div></div>
                <Switch v-if="list.canManage" :model-value="a.state === 'on'" :aria-label="`${a.name} is ${a.state}`" data-testid="automation-toggle" class="shrink-0 self-center" @update:model-value="toggle(a, $event)" />
              </div>
            </div>
          </template>
          <div v-else class="empty" data-testid="automations-empty">
            <Zap :size="20" class="text-muted" aria-hidden="true" />
            <b>No automations yet</b>
            <span>An automation gives an agent work when something happens: a post in a channel, for now.</span>
          </div>
          <!-- the hosts outgoing webhooks may call: everyone sees them, admins change them -->
          <div class="hosts mt-4" data-testid="allowed-hosts">
            <div class="flex flex-wrap items-center gap-2 text-[13px]"><b class="font-medium">Allowed hosts</b><span class="text-muted">outgoing webhooks may call only these</span>
              <Button v-if="hosts.canManage && !editingHosts" variant="ghost" size="sm" class="ml-auto h-6 px-2 text-[12px]" data-testid="edit-hosts" @click="editingHosts = true; hostsText = hosts.hosts.join(', ')">Change</Button></div>
            <div v-if="editingHosts" class="mt-1.5 flex flex-wrap items-center gap-2"><Input v-model="hostsText" class="h-8 min-w-60 flex-1" placeholder="status.lumen.dev, beacon.lumen.dev" data-testid="hosts-input" />
              <Button size="sm" data-testid="save-hosts" @click="saveHosts">Save</Button><Button size="sm" variant="ghost" @click="editingHosts = false">Cancel</Button></div>
            <div v-else class="mt-1 text-[13px] text-muted" data-testid="hosts-list">{{ hosts.hosts.length ? hosts.hosts.join(' · ') : 'None yet' }}<template v-if="!hosts.canManage"> · only admins change them</template></div>
          </div>
          <div v-if="list.canManage" class="mt-4 grid gap-2.5 sm:grid-cols-2 lg:grid-cols-4" data-testid="automation-templates">
            <button type="button" class="tpl" data-testid="template-triage" @click="open('new')"><span class="flex items-center gap-1.5 text-[13.5px] font-medium text-text"><Hash :size="14" aria-hidden="true" />Triage a channel</span>When a post matches, give it to an agent</button>
          </div>
        </div>
      </div>
    </template>
  </section>
</template>

<style scoped>
.note { display: flex; gap: 8px; align-items: flex-start; font-size: 13px; padding: 8px 12px; border-radius: var(--radius-card); background: color-mix(in srgb, var(--text) 4%, transparent); border: 1px solid var(--border); margin: 0 0 14px; color: var(--muted); }
.note b { color: var(--text); font-weight: 500; }
.tab { font-size: 12.5px; padding: 2px 10px; border-radius: 999px; border: 1px solid var(--border); background: none; color: var(--muted); cursor: pointer; }
.tab[aria-selected="true"] { background: color-mix(in srgb, var(--text) 8%, transparent); color: var(--text); font-weight: 500; }
.alist { border: 1px solid var(--border); border-radius: var(--radius-card); background: var(--panel-bg); overflow: hidden; }
.arow { display: flex; gap: 12px; align-items: flex-start; padding: 12px 14px; }
.arow + .arow { border-top: 1px solid var(--border); }
.arow .ic { width: 30px; height: 30px; border-radius: var(--radius-btn); display: grid; place-items: center; background: var(--accent-dim); color: var(--accent-text); border: 0; cursor: pointer; flex: none; margin-top: 2px; }
.arow[data-state="off"] .ic { background: color-mix(in srgb, var(--text) 7%, transparent); color: var(--muted); }
.arow .name { border: 0; background: none; padding: 0; font-size: 14px; font-weight: 600; color: var(--text); cursor: pointer; text-align: left; }
.arow .name:hover { text-decoration: underline; }
.pill { display: inline-flex; align-items: center; padding: 0 7px; border-radius: 999px; font-size: 11.5px; font-weight: 500; line-height: 19px; }
.pill.on { color: var(--running-text); background: color-mix(in srgb, var(--running) 14%, transparent); }
.pill.off { color: var(--muted); background: color-mix(in srgb, var(--text) 8%, transparent); }
.pill.paused { color: var(--idle-text); background: color-mix(in srgb, var(--idle) 16%, transparent); }
.arow[data-state="paused"] .ic { background: color-mix(in srgb, var(--text) 7%, transparent); color: var(--muted); }
.pill.draft { color: var(--queued-text, var(--accent-text)); background: color-mix(in srgb, var(--queued, var(--accent)) 16%, transparent); }
.arow[data-state="draft"] .ic { background: color-mix(in srgb, var(--text) 7%, transparent); color: var(--muted); }
.empty { display: flex; flex-direction: column; align-items: center; gap: 4px; padding: 28px 16px; border: 1px dashed var(--border); border-radius: var(--radius-card); font-size: 13px; color: var(--muted); text-align: center; }
.empty b { color: var(--text); font-weight: 600; font-size: 14px; }
.hosts { border: 1px solid var(--border); border-radius: var(--radius-card); padding: 10px 14px; background: var(--panel-bg); }
.tpl { display: flex; flex-direction: column; gap: 4px; text-align: left; padding: 10px 12px; border: 1px solid var(--border); border-radius: var(--radius-card); background: none; font-size: 12.5px; color: var(--muted); cursor: pointer; }
.tpl:hover { background: color-mix(in srgb, var(--text) 4%, transparent); }
</style>
