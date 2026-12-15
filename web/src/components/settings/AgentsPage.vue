<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { Plus, ChevronRight } from 'lucide-vue-next'
import { store, memberById } from '../../store'
import { agentSettingsPath, newAgentPath } from '../../settings'
import { AGENT_FILTERS, agentsYouSee, filterAgents, inYourProjects, loadAgentsInYourProjects, type AgentFilter } from '../../agentsYouSee'
import SettingsPage from './SettingsPage.vue'
import MemberAvatar from '../MemberAvatar.vue'
import AgentBadge from '../AgentBadge.vue'
import StatusDot from '../StatusDot.vue'
import { Button } from '@/components/ui/button'
import { EmptyState } from '@/components/ui/empty-state'
import { Term } from '@/components/ui/term'

// Settings › Agents (the agent half of what was People & agents): every agent for an admin; for anyone else the team agents in their projects and
// their own agents (slice 4). All, Team, Personal and Yours narrow it. Each row says who owns it or that it's a team agent, and whether it's online,
// and opens the agent's page (slice 2), where its owner or an admin changes it, disconnects its runner or removes it.
const router = useRouter()
const seen = computed(() => agentsYouSee(store.members, { meId: store.meId, isAdmin: store.isAdmin, inYourProjects: inYourProjects.value }))
const filter = ref<AgentFilter>('all')
const agents = computed(() => filterAgents(seen.value, filter.value, store.meId))
onMounted(loadAgentsInYourProjects)
watch(() => [store.viewsVersion, store.projects.map(p => p.id).join()], loadAgentsInYourProjects)
</script>
<template>
  <SettingsPage title="Agents">
    <template #description>
      <template v-if="store.isAdmin">A <Term term="team">team agent</Term> runs in a <Term term="sandbox">sandbox</Term> on a <Term term="pool">pool</Term> and uses the server's models. A <Term term="personal">personal agent</Term> runs on its owner's <Term term="machine">machine</Term> and answers only to them. Open one to see what it may do.</template>
      <template v-else>The team agents in your projects, and your own agents. <Term term="personal">Personal agents</Term> run on your <Term term="machine">machine</Term>.</template>
    </template>
    <template #actions><Button size="sm" data-testid="settings-new-agent" @click="router.push(newAgentPath)"><Plus :size="14" />New agent</Button></template>
    <div v-if="seen.length" class="mb-3 flex flex-wrap gap-1" role="group" aria-label="Show" data-testid="agent-filters">
      <Button v-for="f in AGENT_FILTERS" :key="f.id" variant="filter" size="sm" class="h-7 px-2.5 text-[12.5px]" :aria-pressed="filter === f.id" :data-active="filter === f.id" :data-filter="f.id" @click="filter = f.id">{{ f.label }}</Button>
    </div>
    <h3 class="m-0 mb-1 text-[11px] font-semibold tracking-[0.05em] text-muted uppercase">Agents — {{ agents.length }}</h3>
    <EmptyState v-if="!seen.length" compact bordered title="No agents yet" description="Use New agent to make one." />
    <EmptyState v-else-if="!agents.length" compact bordered title="None here" :description="filter === 'yours' ? 'You have no personal agent yet.' : 'Try All.'" />
    <ul class="m-0 list-none p-0" data-testid="agents-list">
      <li v-for="m in agents" :key="m.id" class="border-b border-border" :data-agent="m.handle">
        <button type="button" class="row" data-testid="open-agent" :aria-label="`Open ${m.displayName}'s page`" @click="router.push(agentSettingsPath(m.handle))">
          <MemberAvatar :member="m" size="sm" status />
          <span class="min-w-0 flex-1">
            <span class="flex flex-wrap items-center gap-2"><span class="font-medium">{{ m.displayName }}</span><AgentBadge /></span>
            <span class="flex items-center gap-1.5 text-xs text-muted"><StatusDot :state="m.online ? 'online' : 'offline'" />{{ m.placement === 'pool' ? 'team agent' : `owned by ${memberById(m.ownerId ?? 0)?.displayName}` }} · {{ m.online ? 'online' : m.connected ? 'offline' : 'not connected' }}<template v-if="m.about"> · <span class="truncate">{{ m.about }}</span></template></span>
          </span>
          <ChevronRight :size="15" class="shrink-0 text-muted" aria-hidden="true" />
        </button>
      </li>
    </ul>
  </SettingsPage>
</template>
<style scoped>
.row { width: 100%; display: flex; align-items: center; gap: 10px; padding: 8px 6px; margin: 0 -6px; border: 0; border-radius: var(--radius-btn); background: transparent; color: var(--text); text-align: left; cursor: pointer; font-size: 13.5px; transition: background var(--transition); }
.row:hover { background: color-mix(in srgb, var(--text) 5%, transparent); }
</style>
