<script setup lang="ts">
import { computed, ref } from 'vue'
import { Folder, GitBranch, Wrench, Globe, Coins, MessageSquare, Plus, TriangleAlert, Hash, Lock } from 'lucide-vue-next'
import { useRouter } from 'vue-router'
import { store } from '../../../store'
import { draft, type ProjectReach } from '../../../newAgent'
import { projectSettingsPath } from '../../../settings'
import type { Project } from '../../../types'
import NewProject from '../../modals/NewProject.vue'
import { Switch } from '@/components/ui/switch'
import { Button } from '@/components/ui/button'
import { Spinner } from '@/components/ui/spinner'
import { Term } from '@/components/ui/term'

// New agent › What it may do (the prototype's steps 8 and 11): turn it on per project and see there what that gives it, the project's standing
// access, network list and budget, and who answers its asks. Only what PUT /api/projects/{id}/agents/{agentId} accepts is offered: a project's lead
// (or an admin) enables an agent they own, so anyone else reads "<lead> adds agents here" (decision 4). With no project, make one here.
const props = defineProps<{ reaches: Record<number, ProjectReach | undefined>; you: string }>()
const router = useRouter()
const team = computed(() => draft.kind === 'team')
const mayEnable = (p: Project) => p.canEdit
const leadsOf = (p: Project) => props.reaches[p.id]?.leads ?? []
const leadName = (p: Project) => leadsOf(p).map(n => n.split(' ')[0]).join(' or ') || 'Its lead'
function toggle(p: Project, on: boolean) { draft.projects = on ? [...new Set([...draft.projects, p.id])] : draft.projects.filter(id => id !== p.id) }
const making = ref(false)
function made(id: number) { making.value = false; toggle({ id } as Project, true) }
// a personal agent outside projects: the channels it joins, among those you're in
const channels = computed(() => store.channels.filter(c => c.projectId == null && c.kind !== 'direct' && c.kind !== 'voice' && c.memberIds.includes(store.meId ?? 0)))
</script>
<template>
  <h1 class="pt">What it may do</h1>
  <p class="pd">
    <template v-if="team">Turn it on in the projects where it should work. In each one, anyone there can mention it, and it uses that project's <Term term="standing">standing access</Term>. For anything else it asks, and <Term term="answers">whoever answers</Term> decides, for that task only.</template>
    <template v-else>Where people can reach it, and who may give it work. Its asks always come to you.</template>
  </p>
  <template v-if="!team">
    <h3 class="sec">Takes work from</h3>
    <div class="opts two" role="radiogroup" aria-label="Takes work from">
      <button type="button" role="radio" :aria-checked="draft.takesWorkFrom === 'owner'" class="opt" :class="{ on: draft.takesWorkFrom === 'owner' }" data-from="owner" @click="draft.takesWorkFrom = 'owner'">
        <span class="rad" /><span><b>Only you</b><span class="s">Others who mention it see that it's yours.</span></span></button>
      <button type="button" role="radio" :aria-checked="draft.takesWorkFrom === 'members'" class="opt" :class="{ on: draft.takesWorkFrom === 'members' }" data-from="members" @click="draft.takesWorkFrom = 'members'">
        <span class="rad" /><span><b>Anyone in its projects</b><span class="s">You still answer every ask.</span></span></button>
    </div>
  </template>

  <h3 class="sec">Projects</h3>
  <template v-if="!store.projects.length && !making">
    <div class="need" data-testid="no-project"><TriangleAlert :size="14" class="i" aria-hidden="true" />
      <div><b class="font-semibold">No project yet.</b> {{ team ? 'A team agent works in projects' : 'Agents work on code in projects' }}: a project groups channels, its repositories and what agents may use there.</div></div>
    <div class="mt-2.5"><Button size="sm" type="button" data-testid="make-project" @click="making = true"><Plus :size="14" />Make a project</Button></div>
  </template>
  <section v-for="p in store.projects" :key="p.id" class="pcard" :class="{ off: !draft.projects.includes(p.id) }" :data-project="p.name" :aria-label="p.name">
    <div class="hd">
      <Switch v-if="mayEnable(p)" :model-value="draft.projects.includes(p.id)" :aria-label="`Enable in ${p.name}`" :data-testid="`enable-${p.name}`" @update:model-value="(v: boolean) => toggle(p, v)" />
      <Folder :size="16" aria-hidden="true" /><b>{{ p.name }}</b>
      <span class="text-xs text-muted"><template v-if="reaches[p.id]">{{ leadName(p) }} {{ leadsOf(p).length > 1 ? 'lead' : 'leads' }} · {{ reaches[p.id]!.people }} {{ reaches[p.id]!.people === 1 ? 'person' : 'people' }}<template v-if="reaches[p.id]!.channels.length"> · {{ reaches[p.id]!.channels.join(', ') }}</template></template></span>
      <span v-if="!mayEnable(p)" class="chip ml-auto" data-testid="lead-adds-agents">{{ leadName(p) }} adds agents here</span>
    </div>
    <div v-if="draft.projects.includes(p.id)" class="bd">
      <Spinner v-if="!reaches[p.id]" class="my-3" />
      <template v-else>
        <div class="perm" data-perm="repositories"><GitBranch :size="14" class="i" aria-hidden="true" /><span class="k">Repositories</span>
          <span class="v"><div v-for="r in reaches[p.id]!.repositories" :key="r.name"><code>{{ r.name }}</code><span class="s">{{ r.detail }}</span></div><span v-if="!reaches[p.id]!.repositories.length" class="s">None yet</span></span></div>
        <div class="perm" data-perm="tools"><Wrench :size="14" class="i" aria-hidden="true" /><span class="k">Tools</span>
          <span class="v"><div v-for="t in reaches[p.id]!.tools" :key="t.name">{{ t.name }}<span class="s">{{ t.detail }}</span></div><span v-if="!reaches[p.id]!.tools.length" class="s">None yet</span></span></div>
        <template v-if="team">
          <div class="perm" data-perm="network"><Globe :size="14" class="i" aria-hidden="true" /><span class="k">Network</span>
            <span class="v">{{ reaches[p.id]!.network.length ? `${reaches[p.id]!.network.length} host${reaches[p.id]!.network.length === 1 ? '' : 's'}` : 'Only the server and its model gateway' }}<span v-if="reaches[p.id]!.network.length" class="s">{{ reaches[p.id]!.network.join(', ') }}</span></span></div>
          <div class="perm" data-perm="budget"><Coins :size="14" class="i" aria-hidden="true" /><span class="k">Budget</span><span class="v">{{ reaches[p.id]!.budget }}</span></div>
        </template>
        <p class="m-0 mt-1.5 mb-1 text-xs text-muted">This is {{ p.name }}'s <Term term="standing">standing access</Term>: every agent there uses it without asking. Anything else, it asks for.
          <button v-if="p.canEdit" type="button" class="lnk text-xs" @click="router.push(projectSettingsPath(p.id))">Change in {{ p.name }}</button></p>
      </template>
    </div>
  </section>
  <p v-if="store.projects.length && !making" class="m-0 mt-1"><button type="button" class="lnk" data-testid="make-project" @click="making = true"><Plus :size="13" />New project</button></p>
  <div v-if="making" class="inline-box" data-testid="inline-project">
    <div class="mb-2 flex items-center"><b class="text-[13.5px]">New project</b><Button variant="ghost" size="sm" type="button" class="ml-auto" @click="making = false">Cancel</Button></div>
    <NewProject page :on-created="made" />
  </div>

  <template v-if="!team && channels.length">
    <h3 class="sec">Channels outside projects</h3>
    <p class="m-0 mb-2 text-[13px] text-muted">In a project, its channels reach it. Elsewhere, it joins the channels you pick.</p>
    <div class="flex flex-wrap gap-x-5 gap-y-1.5">
      <label v-for="c in channels" :key="c.id" class="flex cursor-pointer items-center gap-1.5 text-[13.5px]">
        <input v-model="draft.channels" type="checkbox" class="size-4 accent-(--accent)" :value="c.id" :data-pick="c.name" />
        <Lock v-if="c.isPrivate" :size="13" class="text-muted" aria-label="Private" /><Hash v-else :size="13" class="text-muted" aria-hidden="true" />{{ c.name }}
      </label>
    </div>
  </template>

  <h3 class="sec">Who answers its asks</h3>
  <div class="card-note"><MessageSquare :size="14" class="shrink-0 text-muted" aria-hidden="true" />
    <span v-if="team">Whoever started the thread. If they don't answer in 30 minutes, the project's leads. Everyone else sees that it's waiting.</span>
    <span v-else>You, {{ you }}, always. Nobody else can approve what it does.</span></div>
  <h3 class="sec">Record full tool output</h3>
  <div class="card-note items-start"><Switch :model-value="draft.recordToolOutput" aria-label="Record full tool output" data-testid="record-tool-output" @update:model-value="(v: boolean) => draft.recordToolOutput = v" />
    <span>Off: CoWork keeps what each tool was asked to do, how much it printed and a fingerprint of it. On: it also keeps the text (up to 64 kB a call), which can include secrets from where it runs.</span></div>
</template>
