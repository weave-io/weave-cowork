<script setup lang="ts">
import { ref, watch } from 'vue'
import { Brain, X } from 'lucide-vue-next'
import { store } from '../../store'
import { budgetPercent, byLayer, loadStartedWith, savedLine, tokensLine, type StartedWith } from '../../memory'
import { Spinner } from '@/components/ui/spinner'

// "What <agent> started with" (memory, slices 1 and 2; steps 3, 4 and 6 of mockups/cowork/memory.html): beside the thread, for each agent in it,
// the memories its harness session started with, grouped by layer, against the budget. Anyone who sees the thread sees it: anyone here could ask
// the agent what it was told. Your own memories show only to you, in a group of their own; nobody else's is shown or counted, to anyone.
// Frozen when the harness session started; a memory forgotten since shows only as a count, never its text.
const props = defineProps<{ threadId: number }>()
const emit = defineEmits<{ close: [] }>()
const data = ref<StartedWith | null>(null), error = ref<string | null>(null)
async function load() {
  try { data.value = await loadStartedWith(props.threadId); error.value = null } catch (e) { error.value = e instanceof Error ? e.message : 'Try again.' }
}
watch(() => [props.threadId, store.memoryVersion, store.feed.thread?.replies.length ?? 0], load, { immediate: true })
type Agent = StartedWith['agents'][number]
const yours = (a: Agent) => a.yours?.memories ?? []
const count = (a: Agent) => a.memories.length + yours(a).length
const tokens = (a: Agent) => a.tokens + (a.yours?.tokens ?? 0)
</script>
<template>
  <aside class="flex min-h-0 flex-col bg-panel-bg" data-testid="memory-panel" aria-label="What the agents started with">
    <div class="flex h-12 shrink-0 items-center gap-2 border-b border-border px-3.5">
      <Brain :size="15" class="text-muted" aria-hidden="true" />
      <h3 class="m-0 flex-1 truncate text-[13.5px] font-medium">{{ data?.agents.length === 1 ? `What ${data.agents[0].handle} started with` : 'What the agents started with' }}</h3>
      <button type="button" class="grid size-7 cursor-pointer place-items-center rounded-btn border-0 bg-transparent text-muted hover:bg-text/6 hover:text-text" aria-label="Close" data-testid="memory-panel-close" @click="emit('close')"><X :size="16" /></button>
    </div>
    <div class="thin-scrollbar min-h-0 flex-1 overflow-auto px-3.5 py-3">
      <p v-if="error" class="m-0 text-[13px] text-error-text">{{ error }}</p>
      <div v-else-if="!data" class="grid place-items-center py-6"><Spinner /></div>
      <p v-else-if="!data.agents.length" class="m-0 text-[13px] text-muted">No agent is in this thread yet.</p>
      <section v-for="a in data?.agents ?? []" :key="a.agentId" class="mb-5 grid gap-2" data-testid="memory-panel-agent" :data-agent="a.handle">
        <h4 v-if="data && data.agents.length > 1" class="m-0 text-[13px] font-semibold">{{ a.handle }}</h4>
        <p v-if="!count(a) && !a.forgottenSince" class="m-0 text-[13px] text-muted" data-testid="memory-panel-none">{{ a.handle }} started with no memories.</p>
        <template v-else>
          <div class="text-[13px]" data-testid="memory-panel-tokens">{{ tokensLine(count(a), tokens(a), data!.budget) }}</div>
          <div class="h-1.5 overflow-hidden rounded-full bg-text/10" role="meter" :aria-valuenow="tokens(a)" aria-valuemin="0" :aria-valuemax="data!.budget" aria-label="Of the budget">
            <i class="block h-full rounded-full bg-accent" :style="{ width: `${budgetPercent(tokens(a), data!.budget)}%` }" />
          </div>
          <p class="m-0 text-[12px] text-muted">Frozen when the harness session started, so memories saved since reach its next one.</p>
          <div v-for="g in byLayer(a.memories)" :key="g.name" class="grid gap-1.5" data-testid="memory-panel-layer">
            <div class="mt-1 flex items-center justify-between text-[11.5px] font-semibold tracking-[0.04em] text-muted uppercase"><span>{{ g.name }}</span><span>{{ g.memories.length }}</span></div>
            <div v-for="x in g.memories" :key="x.memory.id" class="rounded-btn border border-border bg-card-bg px-2.5 py-2 text-[13px]" data-testid="memory-panel-memory">
              <div class="break-words">{{ x.memory.text }}</div>
              <div class="mt-0.5 text-[11.5px] text-muted">{{ x.memory.kind }} · {{ savedLine(x.memory.kind === 'told' ? (x.memory.toldBy?.name ?? x.memory.savedBy.name) : x.memory.savedBy.name, x.memory.createdAt) }}</div>
            </div>
          </div>
          <div v-if="yours(a).length" class="grid gap-1.5" data-testid="memory-panel-yours">
            <div class="mt-1 flex items-center justify-between text-[11.5px] font-semibold tracking-[0.04em] text-muted uppercase"><span>Yours · only you see this group</span><span>{{ yours(a).length }}</span></div>
            <div v-for="m in yours(a)" :key="m.id" class="rounded-btn border border-dashed border-border bg-card-bg px-2.5 py-2 text-[13px]" data-testid="memory-panel-memory">
              <div class="break-words">{{ m.text }}</div>
              <div class="mt-0.5 text-[11.5px] text-muted">{{ m.kind }} · {{ a.yours?.alone ? 'only you are in this conversation' : 'you marked it fine in shared threads' }}</div>
            </div>
          </div>
          <p v-if="a.forgottenSince" class="m-0 text-[12.5px] text-muted" data-testid="memory-panel-forgotten">{{ a.forgottenSince }} forgotten since</p>
          <p v-if="a.leftOut" class="m-0 text-[12.5px] text-muted" data-testid="memory-panel-left-out">{{ a.leftOut }} didn't fit the budget</p>
        </template>
      </section>
      <p v-if="data?.agents.length" class="m-0 border-t border-border pt-3 text-[12px] text-muted" data-testid="memory-panel-rule">Only memories everyone who can talk to the agents here may see are loaded. Another project's memory never is. A person's own memories go in only where they alone can talk to the agent, or in work they gave when they marked them fine in shared threads; only they see them here.</p>
    </div>
  </aside>
</template>
