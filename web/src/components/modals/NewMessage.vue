<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { get, post } from '../../api'
import { store, closeModal, memberById } from '../../store'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { ErrorNote } from '@/components/ui/error-note'
import AppDialog from '../AppDialog.vue'
import MemberAvatar from '../MemberAvatar.vue'
import AgentBadge from '../AgentBadge.vue'

// New message (everyday conversation, slices 6 and 7): to one person, a few people, or an agent. With an agent alone, each message is its own
// thread. Another person's agent comes only with that person; a team agent needs a project you're in, which gives it its repositories and
// budget. Starting one with the same people (and project) again opens the one you have.
interface AgentOption { agentId: number; team: boolean; ownerId: number | null; mayMessage: boolean; why: string | null; projects: { id: number; name: string }[]; needsProject: boolean }
const router = useRouter()
const q = ref(''), picked = ref<number[]>([]), error = ref(''), busy = ref(false), project = ref<number | null>(null)
const agents = ref<AgentOption[]>([])
onMounted(async () => { try { agents.value = await get<AgentOption[]>('/direct/agents') } catch { agents.value = [] } })
const match = (name: string, handle: string) => name.toLowerCase().includes(q.value.toLowerCase()) || handle.includes(q.value.toLowerCase())
const people = computed(() => store.members.filter(m => m.kind === 'person' && !m.removed && m.id !== store.meId && match(m.displayName, m.handle)))
const agentRows = computed(() => agents.value.map(a => ({ a, m: memberById(a.agentId)! })).filter(x => x.m && match(x.m.displayName, x.m.handle)))
// another person's agent may come along with them
const may = (a: AgentOption) => a.mayMessage || (a.ownerId != null && picked.value.includes(a.ownerId))
const toggle = (id: number) => { picked.value = picked.value.includes(id) ? picked.value.filter(x => x !== id) : [...picked.value, id] }
// an agent that can't come any more (its owner was taken out) goes too
watch(picked, p => { const gone = agents.value.filter(a => p.includes(a.agentId) && !may(a)).map(a => a.agentId); if (gone.length) picked.value = p.filter(x => !gone.includes(x)) })
const pickedAgents = computed(() => agents.value.filter(a => picked.value.includes(a.agentId)))
// the projects every picked agent may work in (a team agent must have one; a personal agent may work in its agent folder)
const projects = computed(() => {
  const lists = pickedAgents.value.map(a => a.projects)
  if (!lists.length) return []
  return lists.reduce((acc, l) => acc.filter(p => l.some(x => x.id === p.id)))
})
const needsProject = computed(() => pickedAgents.value.some(a => a.needsProject))
watch(projects, ps => { if (project.value != null && !ps.some(p => p.id === project.value)) project.value = null; if (needsProject.value && project.value == null && ps.length === 1) project.value = ps[0].id })
const ready = computed(() => picked.value.length > 0 && (!needsProject.value || project.value != null))
const onlyAnAgent = computed(() => picked.value.length === 1 && pickedAgents.value.length === 1)
async function start() {
  busy.value = true; error.value = ''
  try {
    const r = await post<{ id: number }>('/direct', { memberIds: picked.value, projectId: pickedAgents.value.length ? project.value : null })
    for (let i = 0; i < 40 && !store.channels.some(c => c.id === r.id); i++) await new Promise(res => setTimeout(res, 50))
    closeModal(); router.push(`/c/${r.id}`)
  } catch (e: any) { error.value = e?.message ?? "Couldn't start it. Try again." }
  finally { busy.value = false }
}
</script>
<template>
  <AppDialog title="New message" description="To one person, a few people, or an agent. With an agent, each message is its own thread." @close="closeModal">
    <div class="grid gap-2.5">
      <Input v-model="q" placeholder="Find a person or an agent" aria-label="Find a person or an agent" data-testid="new-message-find" />
      <div class="grid gap-0.5" role="listbox" aria-multiselectable="true" data-testid="new-message-people">
        <div class="px-2 pt-1 text-[12px] font-medium text-muted">People</div>
        <button v-for="m in people" :key="m.id" type="button" role="option" :aria-selected="picked.includes(m.id)" :data-person="m.handle"
          class="flex w-full cursor-pointer items-center gap-2.5 rounded-btn border-0 bg-transparent px-2 py-1.5 text-left text-text hover:bg-text/5" @click="toggle(m.id)">
          <MemberAvatar :member="m" size="sm" /><span class="min-w-0 flex-1"><span class="block text-[13.5px] font-medium">{{ m.displayName }}</span><span class="block text-[12px] text-muted">@{{ m.handle }}</span></span>
          <input type="checkbox" :checked="picked.includes(m.id)" tabindex="-1" aria-hidden="true" class="accent-(--accent)" />
        </button>
        <div v-if="agentRows.length" class="px-2 pt-2 text-[12px] font-medium text-muted">Agents</div>
        <button v-for="{ a, m } in agentRows" :key="a.agentId" type="button" role="option" :aria-selected="picked.includes(a.agentId)" :aria-disabled="!may(a)" :data-agent="m.handle"
          class="flex w-full items-center gap-2.5 rounded-btn border-0 bg-transparent px-2 py-1.5 text-left text-text" :class="may(a) ? 'cursor-pointer hover:bg-text/5' : 'cursor-default'" @click="may(a) && toggle(a.agentId)">
          <MemberAvatar :member="m" size="sm" :class="!may(a) ? 'opacity-55' : undefined" />
          <span class="min-w-0 flex-1"><span class="flex items-center gap-1.5 text-[13.5px] font-medium" :class="!may(a) && 'opacity-55'">{{ m.displayName }}<AgentBadge /></span>
            <span class="block text-[12px]" :class="may(a) ? 'text-muted' : 'text-idle-text'" data-testid="new-message-why">{{ may(a) ? (a.team ? 'team agent · works in a project you pick' : a.ownerId === store.meId ? 'your agent' : `${memberById(a.ownerId ?? 0)?.displayName}'s agent · takes work from them here, unless they let you in`) : a.why }}</span></span>
          <input v-if="may(a)" type="checkbox" :checked="picked.includes(a.agentId)" tabindex="-1" aria-hidden="true" class="accent-(--accent)" />
        </button>
      </div>
      <label v-if="pickedAgents.length" class="grid gap-1 text-[12.5px]" data-testid="new-message-works-in">
        <span class="font-medium text-muted">{{ needsProject ? 'Which project does it work in?' : 'Where does it work?' }}</span>
        <select v-model="project" class="h-9 rounded-btn border border-input bg-card-bg px-2.5 text-[13.5px] text-text">
          <option v-if="!needsProject" :value="null">In {{ pickedAgents.length === 1 ? 'its' : 'each one\'s' }} agent folder</option>
          <option v-if="needsProject && project == null" :value="null" disabled>Pick a project</option>
          <option v-for="p in projects" :key="p.id" :value="p.id">{{ p.name }}</option>
        </select>
        <span class="text-muted">{{ project != null ? 'The project gives it its repositories, its network list and its budget.' : needsProject ? (projects.length ? 'A team agent works in one of your projects.' : 'None of your projects has all of them.') : 'Nothing from a project: just its own folder.' }}</span>
      </label>
      <ErrorNote v-if="error" :message="error" compact />
    </div>
    <template #footer>
      <Button variant="ghost" @click="closeModal">Cancel</Button>
      <Button :disabled="!ready || busy" data-testid="new-message-start" @click="start">{{ onlyAnAgent ? 'Start' : picked.length > 1 ? 'Start a group message' : 'Start' }}</Button>
    </template>
  </AppDialog>
</template>
