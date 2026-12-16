<script setup lang="ts">
import { computed, watch } from 'vue'
import { Lock } from 'lucide-vue-next'
import { memberById, store } from '../../store'
import { loadBeside, newForTheThreadTab, showTab, side } from '../../sideConversations'
import type { ThreadState } from '../../types'

// The tabs beside a thread (side conversations, slice 3, mockups/cowork/side-conversations.html "Beside the thread"): "Thread", and one per side
// conversation this person has about it ("researcher · only you"), plus the one picked in Talk privately and not sent yet. Only this person
// has them; nobody in the thread sees any. Shown only when there's a side conversation.
const props = defineProps<{ thread: ThreadState }>()

// another thread opened: its own side conversations (one picked in Talk privately for it, before it opened, stays)
async function load(id: number) {
  if (side.threadId !== id) { side.threadId = id; side.list = []; side.pending = null; side.tab = 'thread'; side.feed = null }
  try {
    const list = await loadBeside(id)
    if (side.threadId === id) side.list = Array.isArray(list) ? list : []
  } catch { /* the thread went, or the person lost it */ }
}
watch(() => props.thread.rootId, load, { immediate: true })
// a side conversation moved (its answer, or one started in another window): the list asks again
watch(() => store.viewsVersion, () => load(props.thread.rootId))

const tabs = computed(() => [
  ...side.list.map(s => ({ key: s.threadId as number | 'new', agent: memberById(s.agentId) })),
  ...(side.pending ? [{ key: 'new' as const, agent: memberById(side.pending.agentId) }] : []),
])
const mine = computed(() => side.threadId === props.thread.rootId)
// slice 4: while a side conversation shows, the Thread tab says how many replies its agent hasn't read ("3 new")
const agentShowing = computed(() => memberById(side.list.find(s => s.threadId === side.tab)?.agentId ?? 0))
</script>
<template>
  <div v-if="mine && tabs.length" class="thin-scrollbar flex shrink-0 gap-0.5 overflow-x-auto border-b border-border px-2.5" role="tablist" aria-label="The thread and your side conversations" data-testid="side-tabs">
    <button type="button" role="tab" class="tab" :aria-selected="side.tab === 'thread'" data-testid="thread-tab" @click="showTab('thread')">
      Thread<span v-if="newForTheThreadTab()" class="cnt" data-testid="thread-tab-new" :title="`${agentShowing?.handle ?? 'The agent'} hasn't read these yet`">{{ newForTheThreadTab() }} new</span>
    </button>
    <button v-for="t in tabs" :key="t.key" type="button" role="tab" class="tab priv" :aria-selected="side.tab === t.key"
      :data-testid="t.key === 'new' ? 'side-tab-new' : 'side-tab'" :data-agent="t.agent?.handle" :data-side="t.key" @click="showTab(t.key)">
      <Lock :size="12" aria-hidden="true" />{{ t.agent?.handle ?? 'agent' }} <span class="only">only you</span>
    </button>
  </div>
</template>
<style scoped>
.tab { border: 0; background: none; padding: 8px 10px; font-size: 13px; color: var(--muted); cursor: pointer; border-bottom: 2px solid transparent; margin-bottom: -1px;
  display: inline-flex; gap: 6px; align-items: center; white-space: nowrap; }
.tab:hover { color: var(--text); }
.tab[aria-selected="true"] { color: var(--text); border-color: var(--accent); font-weight: 500; }
.tab.priv[aria-selected="true"] { border-color: var(--private); }
.tab.priv svg { color: var(--private); }
.only { font-size: 11px; color: var(--muted); font-weight: 400; }
.cnt { font-size: 11px; line-height: 16px; background: var(--accent); color: #fff; border-radius: 999px; padding: 0 6px; font-weight: 600; }
</style>
