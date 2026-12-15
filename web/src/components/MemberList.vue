<script setup lang="ts">
import { statusLine } from '../status'
import { computed } from 'vue'
import { useRouter } from 'vue-router'
import { newAgentPath } from '../settings'
import { Activity, Pencil, Plus } from 'lucide-vue-next'
import { store, currentChannel, channelMembers, channelServices, channelAutomations, memberById, openModal } from '../store'
import { Button } from '@/components/ui/button'
import MemberAvatar from './MemberAvatar.vue'
import AgentBadge from './AgentBadge.vue'

const router = useRouter()
const members = computed(() => channelMembers(currentChannel.value))
const people = computed(() => members.value.filter(m => m.kind === 'person'))
const agents = computed(() => members.value.filter(m => m.kind === 'agent'))
// services that may post here (a CI job): not members, listed apart and only where they post
const services = computed(() => channelServices(currentChannel.value?.id))
// automations that watch this channel (Automations): not members either; what each does, or that it started the open thread
const automations = computed(() => channelAutomations(currentChannel.value?.id))
const startedHere = computed(() => store.feed.thread?.root.threadAutomation?.automationId ?? null)
const givesTo = (agentIds: number[]) => agentIds.length ? `gives work to ${agentIds.map(id => memberById(id)?.handle ?? 'an agent').join(', ')}` : 'posts here'
</script>
<template>
  <aside class="thin-scrollbar min-h-0 overflow-auto bg-panel-bg px-2 py-3" aria-label="Members" data-testid="member-list">
    <!-- the refresh: quiet sentence-case labels and smaller rows -->
    <div class="px-2 pb-1 text-[12.5px] font-medium text-muted">People — {{ people.length }}</div>
    <div v-for="m in people" :key="m.id" class="flex items-center gap-2 rounded-btn px-2 py-1">
      <MemberAvatar :member="m" size="sm" />
      <span class="min-w-0"><span class="block truncate text-[13px] font-medium">{{ m.displayName }}<span v-if="m.id === store.meId" class="font-normal text-muted"> (you)</span></span>
        <span class="block truncate text-[12px] text-muted" :data-status="m.personStatus ? m.handle : undefined">{{ statusLine(m) || `@${m.handle}${m.role === 'admin' ? ' · admin' : ''}` }}</span></span>
    </div>
    <div class="px-2 pt-4 pb-1 text-[12.5px] font-medium text-muted">Agents — {{ agents.length }}</div>
    <div v-for="m in agents" :key="m.id" class="agent-row relative flex items-center gap-2 rounded-btn px-2 py-1" :data-agent="m.handle">
      <MemberAvatar :member="m" size="sm" status />
      <span class="min-w-0 flex-1"><span class="flex min-w-0 items-center gap-1.5 text-[13px] font-medium"><span class="truncate">{{ m.displayName }}</span> <AgentBadge class="shrink-0" /></span>
        <!-- a personal agent with no runner yet can't take any work: its owner sees it here, not as a request (decided 12 December 2026) -->
        <span class="block truncate text-[12px]" :class="!m.connected && m.ownerId === store.meId ? 'text-idle-text' : 'text-muted'" data-testid="agent-sub">{{ !m.connected && m.ownerId === store.meId ? 'no runner yet · connect one' : `${!m.connected ? 'no runner yet' : m.online ? 'online' : 'offline'} · ${m.placement === 'pool' ? 'team agent' : `owned by ${memberById(m.ownerId ?? 0)?.displayName}`}` }}</span></span>
      <span class="row-actions flex shrink-0 items-center">
      <Button variant="toolbar-icon" size="toolbar" class="shrink-0" data-testid="agent-activity-row" :aria-label="`${m.displayName}'s activity`" title="Activity" @click="openModal('agent-activity', { id: m.id })"><Activity :size="14" /></Button>
      <Button v-if="store.isAdmin || m.ownerId === store.meId" variant="toolbar-icon" size="toolbar" class="shrink-0" data-testid="edit-agent-row" :aria-label="`Edit ${m.displayName}`" title="Edit" @click="openModal('edit-agent', { id: m.id })"><Pencil :size="14" /></Button>
      </span>
    </div>
    <p v-if="!agents.length" class="m-0 px-2 text-xs text-muted">No agents here yet.</p>
    <template v-if="services.length">
      <div class="px-2 pt-4 pb-1 text-[12.5px] font-medium text-muted" data-testid="member-list-services">Services — {{ services.length }}</div>
      <div v-for="s in services" :key="s.id" class="flex items-center gap-2 rounded-btn px-2 py-1" :data-service="s.displayName">
        <MemberAvatar :member="s" size="sm" />
        <span class="min-w-0"><span class="block truncate text-[13px] font-medium">{{ s.displayName }}</span>
          <span class="block truncate text-[12px] text-muted">service · posts only</span></span>
      </div>
    </template>
    <template v-if="automations.length">
      <div class="px-2 pt-4 pb-1 text-[12.5px] font-medium text-muted" data-testid="member-list-automations">Automations here — {{ automations.length }}</div>
      <RouterLink v-for="a in automations" :key="a.id" :to="`/p/${a.projectId}/automations/${a.id}`" class="flex items-center gap-2 rounded-btn px-2 py-1 text-text no-underline hover:bg-text/5" :data-automation="a.displayName">
        <MemberAvatar :member="a" size="sm" />
        <span class="min-w-0"><span class="block truncate text-[13px] font-medium">{{ a.displayName }}</span>
          <span class="block truncate text-[12px] text-muted">{{ startedHere === a.id ? 'started this thread' : a.form ? `from a form · ${givesTo(a.agentIds)}` : givesTo(a.agentIds) }}</span></span>
      </RouterLink>
    </template>
    <Button variant="toolbar-icon" size="sm" class="mx-1 mt-3 h-7 gap-1 px-2 text-[12.5px] font-normal text-accent-text hover:text-accent-text" @click="router.push(newAgentPath)"><Plus :size="14" />New agent</Button>
  </aside>
</template>
<style scoped>
/* With a mouse, an agent's Activity and Edit show over the end of its row on hover or keyboard focus, so its name and badge have the
   row's width (they used to run under the buttons). On a touch screen they stay in the row. */
@media (hover: hover) {
  .row-actions { position: absolute; top: 50%; right: 4px; transform: translateY(-50%); opacity: 0; border-radius: var(--radius-btn);
    background: var(--panel-bg); box-shadow: -10px 0 10px -2px var(--panel-bg); transition: opacity .12s; }
  .agent-row:hover .row-actions, .agent-row:focus-within .row-actions { opacity: 1; }
}
</style>
