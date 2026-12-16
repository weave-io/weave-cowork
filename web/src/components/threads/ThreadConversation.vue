<script setup lang="ts">
import { computed, nextTick, ref, watch } from 'vue'
import { memberById } from '../../store'
import type { ThreadState, ThreadAgent } from '../../types'
import PostItem from '../PostItem.vue'
import AgentReminders from './AgentReminders.vue'
import YourMemoryCards from './YourMemoryCards.vue'
import OutgoingPost from '../OutgoingPost.vue'
import { outgoingIn } from '../../sending'
import { archivedLine, poolWaits, shortDay, threadPath } from '../../threads'
import { Archive, BookOpen, Clock, Link2 } from 'lucide-vue-next'
import { RouterLink } from 'vue-router'
import { linesAt, type TimedLine } from '../../sideConversations'
import ToolRun from './ToolRun.vue'
import { segments } from './turn'
import DraftReplyCard from './DraftReplyCard.vue'
import OffTheRecordBanner from './OffTheRecordBanner.vue'
import { drafts, loadDrafts, placeCards } from '../../sideConversations'

// A thread's conversation: the opening post, every reply, tool rows, asks, cards and the outcome. It follows the end while the reader is
// there: whether they were is measured before the new rows grow it (a sandbox's card is tall).
// plain: a side conversation's thread (slice 3), with no "N replies" line after its first message; #before goes above it (its banner)
// lines: quiet lines among the replies, each where its time falls (a side conversation's "researcher read 3 new replies since it last read")
const props = defineProps<{ thread: ThreadState; wide?: boolean; plain?: boolean; lines?: TimedLine[] }>()
const scroller = ref<HTMLElement | null>(null)
defineExpose({ scroller })

let atEnd = true
const outgoing = computed(() => outgoingIn(props.thread.root.channelId, props.thread.rootId))
// a reply still waiting for a team agent whose pool is offline, or whose sandbox can't come back, says so under it
const waits = computed(() => poolWaits(props.thread.agents).marks)
const last = () => [props.thread.replies.length, props.thread.replies.at(-1)?.body.length, props.thread.replies.at(-1)?.meta?.state, outgoing.value.map(m => m.state + m.slow).join()]
watch(last, () => {
  const s = scroller.value
  atEnd = !s || s.scrollHeight - s.scrollTop - s.clientHeight < 160
}, { flush: 'pre' })
watch(last, async () => {
  await nextTick()
  const s = scroller.value
  if (s && atEnd) s.scrollTop = s.scrollHeight
}, { flush: 'post' })
watch(() => props.thread.rootId, async () => { await nextTick(); if (scroller.value) scroller.value.scrollTop = scroller.value.scrollHeight }, { immediate: true })

// a side conversation (its root is about another thread): the agent's draft replies, each under its reply in the turn it drafted it in
const isSide = computed(() => props.thread.root.meta?.about?.threadId != null)
watch(() => props.thread.rootId, id => { if (isSide.value) void loadDrafts(id) }, { immediate: true })
const cards = computed(() => placeCards(isSide.value ? drafts.bySide[props.thread.rootId] ?? [] : [], props.thread.replies.map(r => r.id)))

const nameOf = (id: number) => memberById(id)?.displayName ?? 'Someone'
const isOnline = (a: ThreadAgent) => a.placement === 'pool' ? a.online : memberById(a.id)?.online ?? a.online
const replies = () => props.thread.replies.filter(r => r.kind === 'text').length
// the live line: an agent's tool calls in a row are one run; it's live while a call in it runs, or while it's the end of the thread and its
// agent's turn goes on. A finished run folds to one line, timed to what came after it.
const parts = computed(() => segments(props.thread.replies))
const busy = (id: number) => props.thread.agents.some(a => a.id === id && a.busy && !a.pausedBy)
const live = (i: number) => {
  const s = parts.value[i]
  return s.kind === 'tools' && (s.posts.some(p => p.meta?.status !== 'completed' && p.meta?.status !== 'failed') || (i === parts.value.length - 1 && busy(s.agentId)))
}
const placed = computed(() => linesAt(parts.value.map(s => (s.kind === 'post' ? s.post : s.posts[0]).createdAt), props.lines ?? []))
const until = (i: number) => { const next = parts.value[i + 1]; return next ? (next.kind === 'post' ? next.post : next.posts[0]).createdAt : null }
// an agent whose turn goes on with nothing running and nothing being written yet: a live line of its own says it's thinking
const thinking = computed(() => {
  const end = parts.value.at(-1)
  return props.thread.agents.filter(a => a.busy && !a.pausedBy && isOnline(a)
    && !(end?.kind === 'tools' && end.agentId === a.id) && !(end?.kind === 'post' && end.post.authorId === a.id && end.post.streaming))
})
</script>
<template>
  <div ref="scroller" class="thin-scrollbar min-h-0 flex-1 overflow-auto px-1.5 py-2.5">
    <div :class="wide && 'mx-auto max-w-[920px]'">
      <slot name="before" />
      <OffTheRecordBanner v-if="!plain" :thread="thread" />
      <RouterLink v-if="thread.summary?.continues" :to="threadPath(thread.root.channelId, thread.summary.continues.rootId)" data-testid="continues-card"
        class="continues mx-2.5 mt-1 mb-2 grid max-w-[620px] gap-1 rounded-card border bg-card-bg px-3 py-2.5 text-[13px] no-underline hover:border-border-strong">
        <span class="flex min-w-0 flex-wrap items-center gap-2"><Link2 :size="13" class="shrink-0 text-muted" aria-hidden="true" /><b class="min-w-0 font-semibold">Continues “{{ thread.summary.continues.title }}”</b>
          <span v-if="thread.summary.continues.archived" class="status-pill archived">archived</span></span>
        <span v-if="thread.summary.continues.outcome || thread.summary.continues.branch" class="min-w-0 text-muted" data-testid="continues-outcome">
          <template v-if="thread.summary.continues.outcome">Outcome: {{ thread.summary.continues.summary || thread.summary.continues.outcome }}</template><template v-if="thread.summary.continues.outcome && thread.summary.continues.branch"> · </template><template v-if="thread.summary.continues.branch">branch <code class="break-all">{{ thread.summary.continues.branch }}</code></template>
        </span>
      </RouterLink>
      <PostItem :post="thread.root" in-thread />
      <div v-if="!plain" class="mx-2.5 my-2 flex items-center gap-2.5 text-xs text-muted"><span class="h-px flex-1 bg-border" />{{ replies() }} {{ replies() === 1 ? 'reply' : 'replies' }}<span class="h-px flex-1 bg-border" /></div>
      <template v-for="(seg, i) in parts" :key="seg.kind === 'tools' ? 'run' + seg.posts[0].id : seg.post.id">
        <p v-for="l in placed[i]" :key="l.key" class="quiet-line" data-testid="read-line"><BookOpen :size="13" aria-hidden="true" /><span>{{ l.lead }} <b>{{ l.bold }}</b> {{ l.rest }}</span></p>
        <ToolRun v-if="seg.kind === 'tools'" :posts="seg.posts" :live="live(i)" :until="live(i) ? null : until(i) ?? seg.posts.at(-1)!.createdAt" />
        <template v-else>
          <PostItem :post="seg.post" in-thread />
          <DraftReplyCard v-for="d in cards.under.get(seg.post.id) ?? []" :key="d.id" :draft="d" />
          <p v-if="waits.get(seg.post.id)" class="-mt-1 mb-1 ml-[56px] flex items-center gap-1.5 text-xs text-idle-text" data-testid="post-waits" :data-post="seg.post.id"><Clock :size="12" aria-hidden="true" />{{ waits.get(seg.post.id) }}</p>
        </template>
      </template>
      <DraftReplyCard v-for="d in cards.after" :key="d.id" :draft="d" />
      <p v-for="l in placed[parts.length]" :key="l.key" class="quiet-line" data-testid="read-line"><BookOpen :size="13" aria-hidden="true" /><span>{{ l.lead }} <b>{{ l.bold }}</b> {{ l.rest }}</span></p>
      <div v-for="a in thinking" :key="'t' + a.id" class="my-0.5 ml-[54px] flex items-center gap-2 py-0.5 text-[13px] text-muted" data-testid="live-line">
        <span class="live-glyph" aria-hidden="true"><i /><i /><i /><i /></span>{{ thread.agents.length > 1 ? `${a.handle} is thinking` : 'Thinking' }}
      </div>
      <AgentReminders :root-id="thread.rootId" />
      <YourMemoryCards :root-id="thread.rootId" />
      <p v-if="thread.summary?.archived" class="mx-2.5 my-2 ml-[54px] flex items-start gap-1.5 text-[12.5px] text-text" data-testid="archived-line">
        <Archive :size="13" class="mt-[3px] shrink-0 text-accent-text" aria-hidden="true" /><span><b class="font-semibold">{{ archivedLine(thread.summary.archived, nameOf) }}</b> {{ thread.agents.length ? `${thread.agents.map(a => a.handle).join(', ')} left.` : '' }} <span class="text-muted">· {{ shortDay(thread.summary.archived.at) }}</span></span>
      </p>
      <OutgoingPost v-for="m in outgoing" :key="m.clientId" :message="m" />
      <template v-for="a in thread.agents" :key="'w' + a.id">
        <div v-if="a.placement !== 'pool' && !isOnline(a) && a.queued > 0" class="mx-2.5 my-1.5 rounded-card border border-dashed border-border px-2.5 py-1.5 text-[12.5px] text-muted" data-testid="waiting-runner">
          Waiting for {{ a.displayName }}’s runner. It'll answer when the runner is back.
        </div>
      </template>
    </div>
  </div>
</template>
<style scoped>
.quiet-line { display: flex; align-items: center; gap: 7px; margin: 2px 0; padding: 2px 10px 2px 54px; font-size: 12.5px; color: var(--muted); }
.quiet-line b { color: var(--text); font-weight: 500; }
.quiet-line svg { flex: none; }
.continues { color: var(--text); }
</style>
