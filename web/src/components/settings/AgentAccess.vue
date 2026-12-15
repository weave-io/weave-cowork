<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { Shield, Users, Cpu, Globe, Eye, Folder } from 'lucide-vue-next'
import { get, put, ApiError } from '../../api'
import { store, loadBootstrap, memberById } from '../../store'
import { projectSettingsPath } from '../../settings'
import type { Boundary, Member } from '../../types'
import AgentBoundary from '../AgentBoundary.vue'
import { Button } from '@/components/ui/button'
import { ErrorNote } from '@/components/ui/error-note'
import { Spinner } from '@/components/ui/spinner'
import { Term } from '@/components/ui/term'

// An agent's page › What it may do (docs/build/settings.md, slice 2): one Everywhere card, then a card per project it's enabled in with its
// boundary there (the server's sentences, Boundary.cs), then the projects you can see that it isn't in. Access is changed on the project, by its
// lead; here a project's lead who may add the agent, or an admin, can only enable it, as Add an agent does.
export interface AgentProject { id: number; name: string; leads: string[]; takesWorkFrom: 'owner' | 'members'; boundary: Boundary }
const props = defineProps<{ agent: Member }>()
const router = useRouter()
const projects = ref<AgentProject[] | null>(null), recordsOutput = ref<boolean | null>(null)
const error = ref(''), enabling = ref<number | null>(null)
const team = computed(() => props.agent.placement === 'pool')
const owner = computed(() => memberById(props.agent.ownerId ?? 0)?.displayName ?? 'its owner')
const machine = computed(() => props.agent.runnerHost ?? `${owner.value}'s machine`)
const mayAdmin = computed(() => store.isAdmin || props.agent.ownerId === store.meId)

async function load() {
  try { projects.value = await get(`/agents/${props.agent.id}/projects`) } catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' }
}
onMounted(async () => {
  await load()
  if (mayAdmin.value) { try { recordsOutput.value = !!(await get(`/agents/${props.agent.id}`)).recordToolOutput } catch { /* the row says nothing */ } }
})
watch(() => [store.projects, store.viewsVersion], load)

const notIn = computed(() => store.projects.filter(p => !projects.value?.some(q => q.id === p.id)))
// what PUT /api/projects/{id}/agents/{agentId} allows: a lead (or admin) of the project who owns the agent, or an admin
const mayEnable = (p: { canEdit: boolean }) => p.canEdit && mayAdmin.value
const mayOpen = (id: number) => store.projects.some(p => p.id === id && p.canEdit)
const takesWorkFrom = computed(() => {
  const ps = projects.value ?? []
  if (!ps.length) return { v: 'No project yet', s: 'Enable it in a project for the people there to give it work.' }
  if (ps.every(p => p.takesWorkFrom === 'owner')) return { v: `Only ${owner.value}`, s: '' }
  if (ps.every(p => p.takesWorkFrom === 'members')) return { v: team.value ? 'Anyone in the projects below' : 'Anyone in its projects', s: '' }
  return { v: 'Depends on the project', s: 'Each project below says who.' }
})
async function enable(projectId: number) {
  error.value = ''; enabling.value = projectId
  try { await put(`/projects/${projectId}/agents/${props.agent.id}`, { takesWorkFrom: 'members' }); await loadBootstrap(); await load() }
  catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' } finally { enabling.value = null }
}
</script>
<template>
  <div data-testid="agent-access">
    <p class="pd">
      <template v-if="team">What @{{ agent.handle }} can reach, project by project. It uses each project's <Term term="standing">standing access</Term> without asking; for anything else it asks, and <Term term="answers">whoever answers</Term> decides, for that task only.</template>
      <template v-else>What @{{ agent.handle }} can reach, project by project. It runs on {{ machine }}, so it can reach what that <Term term="machine">machine</Term> can, and {{ owner }} answers its asks.</template>
    </p>
    <section class="pcard" data-testid="agent-everywhere" aria-label="Everywhere">
      <div class="hd"><Shield :size="16" aria-hidden="true" /><b>Everywhere</b></div>
      <div class="bd">
        <div class="perm" data-perm="takesWorkFrom"><Users :size="14" class="i" aria-hidden="true" /><span class="k">Takes work from</span><span class="v">{{ takesWorkFrom.v }}<span v-if="takesWorkFrom.s" class="s">{{ takesWorkFrom.s }}</span></span></div>
        <div class="perm" data-perm="models"><Cpu :size="14" class="i" aria-hidden="true" /><span class="k">Models</span>
          <span v-if="team" class="v"><code>{{ agent.model ?? 'the server’s model' }}</code><span class="s">Through CoWork's gateway. No key in its sandbox.</span></span>
          <span v-else class="v">Its harness's own sign-in on {{ machine }}<span class="s">CoWork doesn't see or count it.</span></span></div>
        <div class="perm" data-perm="network"><Globe :size="14" class="i" aria-hidden="true" /><span class="k">Network</span>
          <span v-if="team" class="v">The server, its model gateway and each project's network list<span class="s">For any other host, the pool's proxy asks whoever started the thread.</span></span>
          <span v-else class="v">Whatever {{ machine }} can reach<span class="s">Its runner has no sandbox.</span></span></div>
        <div v-if="recordsOutput != null" class="perm" data-perm="toolOutput"><Eye :size="14" class="i" aria-hidden="true" /><span class="k">Tool output</span>
          <span class="v">{{ recordsOutput ? 'Recorded in full' : 'Fingerprints only' }}<span class="s">{{ recordsOutput ? 'Up to 64 kB per call, which can include secrets from where it runs.' : 'Full output isn’t recorded.' }}</span></span></div>
      </div>
    </section>
    <Spinner v-if="!projects && !error" class="my-6" />
    <section v-for="p in projects ?? []" :key="p.id" class="pcard" :data-project="p.name" data-enabled="true" :aria-label="p.name">
      <div class="hd"><Folder :size="16" aria-hidden="true" /><b>{{ p.name }}</b><span class="chip ok">enabled</span>
        <span v-if="p.leads.length" class="text-xs text-muted">{{ p.leads.join(', ') }} {{ p.leads.length === 1 ? 'leads' : 'lead' }}</span>
        <button v-if="mayOpen(p.id)" type="button" class="lnk ml-auto" data-testid="agent-project-settings" @click="router.push(projectSettingsPath(p.id))">Project settings</button></div>
      <div class="bd pt-3 pb-3"><AgentBoundary :boundary="p.boundary" /></div>
    </section>
    <section v-for="p in projects ? notIn : []" :key="p.id" class="pcard off" :data-project="p.name" data-enabled="false" :aria-label="p.name">
      <div class="hd"><Folder :size="16" aria-hidden="true" /><b>{{ p.name }}</b><span class="chip">not enabled</span><span class="text-xs text-muted">Nobody there can mention it.</span>
        <Button v-if="mayEnable(p)" size="sm" variant="outline" class="ml-auto" data-testid="enable-in-project" :disabled="enabling != null" @click="enable(p.id)"><Spinner v-if="enabling === p.id" size="sm" />Enable in {{ p.name }}</Button></div>
    </section>
    <ErrorNote v-if="error" :message="error" class="mt-3" />
  </div>
</template>
<style scoped>
.pd { margin: 0 0 16px; max-width: 680px; font-size: 13.5px; color: var(--muted); }
.pcard { border: 1px solid var(--border); border-radius: var(--radius-card); background: var(--card-bg); margin-bottom: 12px; }
.pcard .hd { display: flex; align-items: center; gap: 10px; padding: 12px 16px; border-bottom: 1px solid var(--border); flex-wrap: wrap; min-height: 50px; }
.pcard .hd b { font-size: 14px; }
.pcard .bd { padding: 4px 16px 8px; }
.pcard.off .hd { border-bottom: 0; }
.chip { display: inline-flex; align-items: center; font-size: 11.5px; font-weight: 500; padding: 1px 8px; border-radius: 999px; background: color-mix(in srgb, var(--text) 7%, transparent); color: var(--muted); white-space: nowrap; }
.chip.ok { background: color-mix(in srgb, var(--running) 14%, transparent); color: var(--running-text); }
.lnk { border: 0; background: none; padding: 0; color: var(--muted); font-size: 12.5px; font-weight: 500; cursor: pointer; }
.lnk:hover { color: var(--text); }
.perm { display: grid; grid-template-columns: 24px 140px 1fr; gap: 4px 10px; padding: 10px 0; border-top: 1px solid var(--border); font-size: 13px; align-items: start; }
.perm:first-child { border-top: 0; }
.perm .i { color: var(--muted); margin-top: 3px; }
.perm .k { color: var(--muted); font-size: 12.5px; padding-top: 1px; }
.perm .v .s { display: block; font-size: 12px; color: var(--muted); }
.perm code { font-family: var(--font-mono-stack); font-size: 12px; background: none; padding: 0; }
@media (max-width: 639px) { .perm { grid-template-columns: 22px 1fr; } .perm .v { grid-column: 2; } }
</style>
