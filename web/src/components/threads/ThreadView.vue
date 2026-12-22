<script setup lang="ts">
import { computed, onBeforeUnmount, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { Menu, Layers, ChevronRight, Brain, Ghost } from 'lucide-vue-next'
import { store } from '../../store'
import { send as sendMessage } from '../../sending'
import { isPhone, navOpen } from '../../layout'
import { activeTab, canvas, canvasOpenFor, openInCanvas, tabKey, threadCanvases } from '../../artifacts'
import { loadCanvas } from '../../canvases'
import { Button } from '@/components/ui/button'
import { Spinner } from '@/components/ui/spinner'
import Composer from '../Composer.vue'
import ChannelName from '../ChannelName.vue'
import PoolWaitHint from './PoolWaitHint.vue'
import SessionLines from './SessionLines.vue'
import ThreadConversation from './ThreadConversation.vue'
import ThreadEnd from './ThreadEnd.vue'
import ThreadTitle from './ThreadTitle.vue'
import ThreadMenu from './ThreadMenu.vue'
import WhoGetsThis from './WhoGetsThis.vue'
import WorkspaceButton from './WorkspaceButton.vue'
import AccessChip from './AccessChip.vue'
import MembersButton from '../shell/MembersButton.vue'
import CanvasHost from '../canvas/CanvasHost.vue'
import StartedWithPanel from './StartedWithPanel.vue'
import OpenDocument from '../canvas/document/OpenDocument.vue'
import { documentDialog } from '../../documents'
import { ResizeHandle } from '@/components/ui/resize-handle'
import { CANVAS, useElementWidth, usePanelWidth } from '../../panels'
import SideTabs from './SideTabs.vue'
import SideConversationPane from './SideConversationPane.vue'
import { side } from '../../sideConversations'

// A thread as a full conversation in the main area (its URL is its own, so it can be shared and reloaded): one header line with the channel it
// hangs off (a link back to the post), its title (edited in place), its status, its workspace's branch and ⋯; every reply, tool row, ask and
// the outcome; and its own composer with the session line under it. Brief 9: the canvas sits beside it (mockup A), with the thread's canvases in
// tabs; ?a=<id>&v=<n> opens an artifact and ?canvas=<id>&v=<n> any other canvas, so a link can be copied and a reload keeps it open. Full screen
// gives the canvas the whole area; on a phone the canvas fills the screen.
const route = useRoute(), router = useRouter()
const t = computed(() => store.feed.thread)
const channel = computed(() => store.channels.find(c => c.id === store.feed.channelId) ?? null)
const toPost = () => { if (channel.value && t.value) router.push({ path: `/c/${channel.value.id}`, query: { post: String(t.value.rootId) } }) }
// the reply waits at the end of the thread until the server has it (sending.ts)
async function send(text: string, fileIds: string[] = []) {
  if (!t.value || store.feed.channelId == null) return
  await sendMessage(store.feed.channelId, t.value.rootId, text, { fileIds })
}

// this thread's full view is on screen: the canvas may open here by itself (for whoever started it)
watch(() => t.value?.rootId ?? null, id => { canvas.host = id }, { immediate: true })
onBeforeUnmount(() => { canvas.host = null })

// the URL says which canvas is open (a copied link, a reload): ?a= an artifact, ?canvas= any other canvas (its kind comes with it); the canvas
// keeps the URL in step
function openFromUrl(root: number, kind: string, id: number, version: number | null) {
  const tab = canvas.threadId === root ? canvas.tabs.find(x => x.kind === kind && x.id === id) : undefined
  if (!tab || tab.version !== version || canvas.active !== tabKey({ kind, id })) openInCanvas(root, id, version, kind)
}
watch(() => [t.value?.rootId, route.query.a, route.query.canvas, route.query.v] as const, async ([root, a, other, v]) => {
  if (root == null) return
  const version = typeof v === 'string' && Number(v) ? Number(v) : null
  if (typeof a === 'string' && Number(a)) openFromUrl(root, 'artifact', Number(a), version)
  else if (typeof other === 'string' && Number(other)) {
    const c = await loadCanvas(Number(other), version)
    if (c && c.threadId === root && t.value?.rootId === root) openFromUrl(root, c.kind, c.id, version)
  }
}, { immediate: true })
const open = computed(() => canvasOpenFor(t.value?.rootId))
watch(() => [open.value, canvas.active, activeTab()?.version ?? null] as const, ([isOpen, key, v]) => {
  if (!t.value) return
  const active = isOpen && key ? activeTab() : undefined
  const want: Record<string, string> = !active ? {} : { [active.kind === 'artifact' ? 'a' : 'canvas']: String(active.id), ...(v != null ? { v: String(v) } : {}) }
  const { a: _a, canvas: _c, v: _v, ...rest } = route.query
  if (['a', 'canvas', 'v'].some(k => String(route.query[k] ?? '') !== String(want[k] ?? ''))) router.replace({ query: { ...rest, ...want } })
})

// brief 10: the canvas's width, dragged on its left edge and remembered (48% of the area by default, 420 to 860 px)
const wrap = ref<HTMLElement | null>(null)
const room = useElementWidth(wrap)
const canvasWidth = usePanelWidth(CANVAS, () => room.value, r => Math.min(860, Math.max(420, r * 0.48)))

// "What <agent> started with" (memory, slice 1): a panel beside the thread, from the header's Memory button; closed when another thread opens
const memoryOpen = ref(false)
watch(() => t.value?.rootId ?? null, () => { memoryOpen.value = false })

const titleRef = ref<InstanceType<typeof ThreadTitle> | null>(null)
// a side conversation's tab is showing instead of the thread (side conversations, slice 3)
const sideShowing = computed(() => !!t.value && side.threadId === t.value.rootId && side.tab !== 'thread')
const shown = computed(() => t.value ? threadCanvases(t.value.replies) : [])
// "3 canvases": every canvas the thread shows, in tabs, the first one in front
function showAll() {
  const root = t.value?.rootId
  if (root == null || !shown.value.length) return
  for (const c of shown.value) if (!(canvas.threadId === root && canvas.tabs.some(x => x.kind === c.kind && x.id === c.id))) openInCanvas(root, c.id, null, c.kind)
  canvas.active = tabKey(shown.value[0])
}
</script>
<template>
  <div ref="wrap" class="flex min-h-0 min-w-0 flex-1" data-testid="thread-view-wrap" :style="{ '--canvas-w': `${canvasWidth.width.value}px` }">
    <main v-show="!(open && (canvas.full || isPhone))" class="flex min-h-0 min-w-0 flex-1 flex-col" data-testid="thread-view">
      <template v-if="t">
        <header class="flex h-12 shrink-0 items-center gap-2 border-b border-border px-3 sm:px-4">
          <Button v-if="isPhone" variant="toolbar-icon" size="toolbar-lg" aria-label="Open menu" data-testid="phone-menu" @click="navOpen = true"><Menu :size="18" /></Button>
          <button v-if="channel && !isPhone" type="button" class="flex shrink-0 cursor-pointer items-center gap-0.5 rounded-[5px] border-0 bg-transparent p-0 text-[13px] text-muted hover:text-text"
            title="Back to the post in the channel" data-testid="thread-channel-link" @click="toPost">
            <ChannelName :channel-id="channel.id" /><ChevronRight :size="14" class="opacity-60" aria-hidden="true" />
          </button>
          <ThreadTitle ref="titleRef" :thread="t" />
          <span v-if="t.summary?.archived" class="status-pill archived shrink-0" data-testid="thread-archived-pill">archived</span>
          <span v-if="t.summary?.offTheRecord" class="flex shrink-0 items-center gap-1 rounded-full bg-text/8 px-2 py-px text-[12px] text-muted" title="Off the record: nothing new is saved to memory from this thread" data-testid="thread-off-the-record-pill"><Ghost :size="12" aria-hidden="true" /><span class="max-sm:hidden">off the record</span></span>
          <AccessChip :agents="t.agents" />
          <button v-if="shown.length" type="button" class="flex shrink-0 cursor-pointer items-center gap-1 rounded-full border-0 bg-accent-dim px-2 py-px text-[12px] font-medium text-accent-text hover:brightness-110" title="Canvases in this thread" data-testid="thread-canvases" @click="showAll">
            <Layers :size="12" aria-hidden="true" />{{ shown.length }}<span class="max-sm:hidden">&nbsp;{{ shown.length === 1 ? 'canvas' : 'canvases' }}</span></button>
          <span class="ml-auto flex min-w-0 shrink items-center gap-0.5">
            <WorkspaceButton :agents="t.agents" :compact="isPhone" />
            <button type="button" class="flex h-7 shrink-0 cursor-pointer items-center gap-1.5 rounded-btn border-0 bg-transparent px-2 text-[12.5px] text-muted transition-colors hover:bg-text/6 hover:text-text"
              :class="[memoryOpen && 'bg-text/6 text-text', isPhone && 'w-7 justify-center px-0']" :aria-pressed="memoryOpen" title="What the agents started with"
              data-testid="thread-memory" @click="memoryOpen = !memoryOpen"><Brain :size="15" aria-hidden="true" /><span v-if="!isPhone">Memory</span></button>
            <ThreadMenu v-if="channel" :thread="t" :channel-id="channel.id" @rename="titleRef?.edit()" />
            <MembersButton v-if="!isPhone && !open" />
          </span>
        </header>
        <SideTabs :thread="t" />
        <SideConversationPane v-if="sideShowing" :thread="t" :wide="!open && !isPhone" />
        <template v-else>
        <ThreadConversation :thread="t" :wide="!open" />
        <div :class="!isPhone && !open && 'mx-auto w-full max-w-[944px]'"><ThreadEnd :thread="t"><PoolWaitHint :agents="t.agents" /><Composer placeholder="Reply in thread…" :channel-id="t.root.channelId" :thread-id="t.rootId" @send="send"><template #under="{ text, giveTo }"><WhoGetsThis :thread="t" :text="text" @give="giveTo" /><SessionLines :agents="t.agents" :automation="t.root.threadAutomation" /></template></Composer></ThreadEnd></div>
        </template>
      </template>
      <div v-else class="grid flex-1 place-items-center"><Spinner /></div>
    </main>
    <StartedWithPanel v-if="memoryOpen && t" :thread-id="t.rootId" class="border-border" :class="isPhone ? 'fixed inset-0 z-40 w-full' : 'w-[340px] shrink-0 border-l'" @close="memoryOpen = false" />
    <ResizeHandle v-if="open && t && channel && !isPhone && !canvas.full" :panel="canvasWidth" />
    <OpenDocument v-if="t && documentDialog.threadId === t.rootId" :thread-id="t.rootId" @close="documentDialog.threadId = null" />
    <CanvasHost v-if="open && t && channel" :channel-id="channel.id" :thread-id="t.rootId" :archived="!!t.summary?.archived"
      class="border-border" :class="isPhone ? 'fixed inset-0 z-40 w-full' : canvas.full ? 'min-w-0 flex-1' : 'w-(--canvas-w) shrink-0 border-l'" />
  </div>
</template>
