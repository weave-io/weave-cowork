<script setup lang="ts">
import type { ThreadAgent } from '../../types'
import { answersName, type ThreadAutomation } from '../../automations'
import { store } from '../../store'
import StatusDot from '../StatusDot.vue'
import { dot, shortCommand, status, where, whereWarns } from './session'

// The harness session behind a thread, one quiet line per agent under the thread's composer: the agent, its harness (or "team agent"),
// where it works, what it used, and whether it's working. The branch is the header's workspace button; who started it is in the ⋯ menu.
// A thread an automation's run started says where asks go, and which automation: "asks go to Rosa (Triage failed deploys)".
defineProps<{ agents: ThreadAgent[]; automation?: ThreadAutomation | null }>()
const projectOf = (id: number) => store.automations.find(a => a.id === id)?.projectId ?? 0
</script>
<template>
  <div v-for="a in agents" :key="a.id" class="flex flex-wrap items-center gap-x-1.5 gap-y-0.5 px-2 pt-1.5 text-[12.5px] text-muted" data-testid="session-line">
    <span class="font-medium text-text/80">@{{ a.handle }}</span>
    <span v-if="a.placement === 'pool'" data-testid="session-team-agent">· team agent</span>
    <span v-else :title="a.harnessCommand.join(' ')" data-testid="session-command">· <span class="font-mono text-[11.5px]">{{ shortCommand(a.harnessCommand) }}</span></span>
    <span v-if="where(a)" :class="whereWarns(a) && 'text-idle-text'" data-testid="session-where">· {{ where(a) }}</span>
    <span v-if="automation && a === agents[0]" data-testid="session-automation">· asks go to {{ answersName(automation) }} (<RouterLink :to="`/p/${projectOf(automation.automationId)}/automations/${automation.automationId}`" class="text-accent-text hover:underline">{{ automation.name }}</RouterLink>)</span>
    <span v-if="a.usage?.tokens" data-testid="session-usage">· {{ a.usage.tokens.toLocaleString() }} tokens<template v-if="a.usage.cost != null"> · ${{ a.usage.cost.toFixed(2) }}</template></span>
    <span class="ml-auto flex items-center gap-1.5" data-testid="agent-status">
      <StatusDot :state="dot(a)" />
      {{ status(a) }}
    </span>
  </div>
</template>
