<script setup lang="ts">
import { computed } from 'vue'
import { useRouter } from 'vue-router'
import { Plus, ChevronRight } from 'lucide-vue-next'
import { store, memberById } from '../../store'
import { agentSettingsPath, newAgentPath } from '../../settings'
import SettingsPage from './SettingsPage.vue'
import MemberAvatar from '../MemberAvatar.vue'
import AgentBadge from '../AgentBadge.vue'
import StatusDot from '../StatusDot.vue'
import { Button } from '@/components/ui/button'
import { EmptyState } from '@/components/ui/empty-state'

// Settings › Agents (the agent half of what was People & agents): every agent, who owns it or that it's a team agent, and whether it's online.
// Each row opens the agent's page (slice 2), where its owner or an admin changes it, disconnects its runner or removes it.
const router = useRouter()
const agents = computed(() => store.members.filter(m => m.kind === 'agent' && !m.removed))
</script>
<template>
  <SettingsPage title="Agents" description="Agents are members like people: people mention them, and each thread with one is a harness session. A team agent runs in a sandbox on a pool; a personal agent runs on its owner's machine. Open one to see what it may do.">
    <template #actions><Button size="sm" data-testid="settings-new-agent" @click="router.push(newAgentPath)"><Plus :size="14" />New agent</Button></template>
    <h3 class="m-0 mb-1 text-[11px] font-semibold tracking-[0.05em] text-muted uppercase">Agents — {{ agents.length }}</h3>
    <EmptyState v-if="!agents.length" compact bordered title="No agents yet" description="Use New agent to make one." />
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
