<script setup lang="ts">
import { computed, onBeforeUnmount, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { store } from '../store'
import { send as sendMessage } from '../sending'
import { X, Maximize2 } from 'lucide-vue-next'
import { Button } from '@/components/ui/button'
import Composer from './Composer.vue'
import SessionLines from './threads/SessionLines.vue'
import ThreadConversation from './threads/ThreadConversation.vue'
import PoolWaitHint from './threads/PoolWaitHint.vue'
import ThreadEnd from './threads/ThreadEnd.vue'
import { threadPath } from '../threads'
import ThreadTitle from './threads/ThreadTitle.vue'
import ThreadMenu from './threads/ThreadMenu.vue'
import WhoGetsThis from './threads/WhoGetsThis.vue'
import WorkspaceButton from './threads/WorkspaceButton.vue'
import AccessChip from './threads/AccessChip.vue'
import { canvas } from '../artifacts'
import SideTabs from './threads/SideTabs.vue'
import SideConversationPane from './threads/SideConversationPane.vue'
import { side } from '../sideConversations'

// A thread's quick look beside the channel (from a post's "N replies"); "Open full view" gives it the main area.
const emit = defineEmits<{ close: [] }>()
const router = useRouter()
const t = computed(() => store.feed.thread)
const titleRef = ref<InstanceType<typeof ThreadTitle> | null>(null)
// a side conversation's tab is showing instead of the thread (side conversations, slice 3)
const sideShowing = computed(() => !!t.value && side.threadId === t.value.rootId && side.tab !== 'thread')
const full = () => { if (t.value && store.feed.channelId != null) router.push(threadPath(store.feed.channelId, t.value.rootId)) }
// the canvas opens by itself for whoever started the thread: from the quick look, that means the full view, with the artifact in the canvas
watch(() => t.value?.rootId ?? null, id => { canvas.panel = id }, { immediate: true })
onBeforeUnmount(() => { canvas.panel = null })
watch(() => canvas.request, req => {
  if (!req || store.feed.channelId == null || req.threadId !== t.value?.rootId) return
  canvas.request = null
  router.push({ path: threadPath(store.feed.channelId, req.threadId), query: req.kind === 'artifact' ? { a: String(req.id) } : { canvas: String(req.id) } })
})
// the reply waits at the end of the thread until the server has it (sending.ts)
async function send(text: string, fileIds: string[] = []) {
  if (!t.value || store.feed.channelId == null) return
  await sendMessage(store.feed.channelId, t.value.rootId, text, { fileIds })
}
</script>
<template>
  <aside v-if="t" class="flex min-h-0 min-w-0 flex-col bg-panel-bg" aria-label="Thread" data-testid="thread-panel">
    <div class="flex h-12 shrink-0 items-center gap-2 border-b border-border px-3.5">
      <ThreadTitle ref="titleRef" :thread="t" />
      <span v-if="t.summary?.archived" class="status-pill archived shrink-0" data-testid="thread-archived-pill">archived</span>
      <AccessChip :agents="t.agents" />
      <span class="ml-auto flex shrink-0 items-center gap-0.5">
        <WorkspaceButton :agents="t.agents" compact />
        <ThreadMenu v-if="store.feed.channelId != null" :thread="t" :channel-id="store.feed.channelId" @rename="titleRef?.edit()" />
        <Button variant="toolbar-icon" size="toolbar" aria-label="Open full view" title="Open full view" data-testid="open-full-view" @click="full"><Maximize2 :size="14" /></Button>
        <Button variant="toolbar-icon" size="toolbar" aria-label="Close thread" @click="emit('close')"><X :size="16" /></Button>
      </span>
    </div>
    <SideTabs :thread="t" />
    <SideConversationPane v-if="sideShowing" :thread="t" />
    <template v-else>
      <ThreadConversation :thread="t" />
      <ThreadEnd :thread="t">
        <PoolWaitHint :agents="t.agents" />
        <Composer placeholder="Reply in thread…" :channel-id="t.root.channelId" :thread-id="t.rootId" @send="send"><template #under="{ text, giveTo }"><WhoGetsThis :thread="t" :text="text" @give="giveTo" /><SessionLines :agents="t.agents" :automation="t.root.threadAutomation" /></template></Composer>
      </ThreadEnd>
    </template>
  </aside>
</template>
