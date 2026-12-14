<script setup lang="ts">
import { computed } from 'vue'
import { GitBranch, Link2, ListChecks } from 'lucide-vue-next'
import { PopoverContent, PopoverPortal, PopoverRoot, PopoverTrigger } from 'reka-ui'
import type { ThreadAgent } from '../../types'
import { menuContentClass } from '@/components/ui/menu-classes'
import { accessLine, accessItems } from './access'

// The thread header's access chip (Connections): how many things a team agent may reach in this task, and the list of them with why: the
// project's standing access, what someone allowed for this task, what waits for an answer, and, once the thread is resolved, that it ended.
// None of it is a token in the sandbox.
const props = defineProps<{ agents: ThreadAgent[] }>()
const items = computed(() => accessItems(props.agents))
const count = computed(() => items.value.filter(i => i.state === 'granted' || i.state === 'standing').length)
const agentNames = computed(() => [...new Set(items.value.map(i => i.agent))])
const title = computed(() => `What ${agentNames.value.join(' and ')} can reach in this task`)
</script>
<template>
  <PopoverRoot v-if="items.length">
    <PopoverTrigger as-child>
      <button type="button" class="flex shrink-0 cursor-pointer items-center gap-1 rounded-full border-0 bg-accent-dim px-2 py-px text-[12px] font-medium text-accent-text hover:brightness-110" :title="title" data-testid="access-chip">
        <Link2 :size="12" aria-hidden="true" />{{ count }}<span class="max-sm:hidden">&nbsp;access</span></button>
    </PopoverTrigger>
    <PopoverPortal>
      <PopoverContent align="start" :side-offset="6" :class="[menuContentClass, 'w-[min(400px,calc(100vw-24px))] p-1.5']" :aria-label="title" data-testid="access-list">
        <h4 class="m-0 mx-2 mt-1 mb-1.5 text-[12.5px] font-semibold text-muted">{{ title }}</h4>
        <div v-for="(i, n) in items" :key="`${i.agent}:${i.resource}:${i.level}:${i.state}`" class="flex items-start gap-2.5 p-2" :class="n > 0 && 'border-t border-border'" :data-access="i.resource" :data-state="i.state">
          <span class="grid size-[26px] shrink-0 place-items-center rounded-btn border border-border text-muted"><ListChecks v-if="i.group === 'tool'" :size="13" /><GitBranch v-else :size="13" /></span>
          <div class="min-w-0">
            <b class="block text-[13px] font-semibold [overflow-wrap:anywhere]" :class="i.state === 'ended' && 'text-muted line-through decoration-1'">{{ i.resource }}</b>
            <div class="text-[12px] text-muted" data-testid="access-why">{{ accessLine(i) }}</div>
            <div v-for="p in i.pushed ?? []" :key="p" class="font-mono text-[11.5px] text-muted" data-testid="access-pushed">{{ p }}</div>
          </div>
        </div>
        <div class="border-t border-border px-2 pt-1.5 pb-1 text-[12px] text-muted">Everything else {{ agentNames.join(' and ') }} asks for first. Nothing here is a token in its sandbox.</div>
      </PopoverContent>
    </PopoverPortal>
  </PopoverRoot>
</template>
