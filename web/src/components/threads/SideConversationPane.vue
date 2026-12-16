<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { Lock, Info } from 'lucide-vue-next'
import { channelMembers, markThreadRead, memberById, store } from '../../store'
import { send as sendMessage, sending, newClientId } from '../../sending'
import { aboutChip, bannerOf, excerpt, readLine, sendFirst, side } from '../../sideConversations'
import { loadSideFeed } from '../../sideState'
import { toast } from '../../toast'
import type { ThreadState } from '../../types'
import Composer from '../Composer.vue'
import ThreadConversation from './ThreadConversation.vue'
import { Spinner } from '@/components/ui/spinner'

// A side conversation in its tab beside the thread (side conversations, slice 3): the private look (a violet wash, the banner that says who sees it
// and what the agent may read), its own thread in the person's direct message with the agent, live, and its reply box with what it's about. The
// one picked in Talk privately and not sent yet shows only the banner; its first message is typed here.
const props = defineProps<{ thread: ThreadState; wide?: boolean }>()
const channel = computed(() => store.channels.find(c => c.id === props.thread.root.channelId) ?? null)
const current = computed(() => typeof side.tab === 'number' ? side.list.find(s => s.threadId === side.tab) ?? null : null)
const agentId = computed(() => current.value?.agentId ?? side.pending?.agentId ?? 0)
const agent = computed(() => memberById(agentId.value))
const handle = computed(() => agent.value?.handle ?? 'the agent')
// not sent yet: what the server will say, worked out from what this page knows (who is in the channel, whose agent it is)
const banner = computed(() => current.value
  ? bannerOf(handle.value, channel.value?.name ?? '', current.value.agentInChannel, current.value.personal)
  : bannerOf(handle.value, channel.value?.name ?? '', channelMembers(channel.value).some(m => m.id === agentId.value), agent.value?.ownerId != null))
const title = computed(() => props.thread.summary?.title || excerpt(props.thread.root.body, 60))
// slice 4: a line each time the agent read the thread ("researcher read 3 new replies since it last read"), where it stands among the replies
const lines = computed(() => (current.value?.reads ?? []).map((r, i) => ({ at: r.at, key: `read-${i}`, ...readLine(handle.value, r, title.value) })))
const chip = computed(() => aboutChip(side.tab === 'new' && side.pending?.postId != null ? side.pending.label : null, title.value))

const t = computed(() => side.feed?.thread && side.feed.thread.rootId === side.tab ? side.feed.thread : null)
// a side conversation's tab shows: its thread, from the server, then live (store.ts applies what arrives to side.feed)
watch(() => [current.value, side.feed === null] as const, ([s, none]) => { if (s && none) loadSideFeed(s.threadId, s.channelId).catch(() => {}) }, { immediate: true })
// what this person reads here is read: its direct message's unread count goes
watch(() => [t.value?.rootId ?? null, t.value?.replies.length ?? 0] as const, ([id]) => { if (id != null) markThreadRead(id) }, { immediate: true })

// the first message starts it (Talk privately); after that a reply in its thread, like any thread's
const first = ref<string | null>(null)
let clientId = newClientId()
async function send(text: string, fileIds: string[] = []) {
  if (side.tab === 'new') {
    first.value = text
    try { await sendFirst({ threadId: props.thread.rootId, postId: side.pending?.postId ?? null, channelId: props.thread.root.channelId }, text, clientId); clientId = newClientId() }
    catch (e: any) {
      toast(e?.message ?? "Couldn't send it. Try again.")
      sending.edit = { channelId: null as unknown as number, threadId: null, body: text, n: Date.now() }      // back into this reply box, to try again
    } finally { first.value = null }
    return
  }
  if (current.value) await sendMessage(current.value.channelId, current.value.threadId, text, { fileIds })
}
</script>
<template>
  <div class="feed-priv flex min-h-0 flex-1 flex-col" data-testid="side-conversation" :data-agent="agent?.handle">
    <ThreadConversation v-if="t" :thread="t" :wide="wide" plain :lines="lines">
      <template #before><div class="banner" :class="banner.outside && 'outside'" data-testid="side-banner"><Lock :size="14" aria-hidden="true" /><span><b>{{ banner.lead }}</b> {{ banner.rest }}</span></div></template>
    </ThreadConversation>
    <div v-else class="thin-scrollbar min-h-0 flex-1 overflow-auto px-1.5 py-2.5">
      <div :class="wide && 'mx-auto max-w-[920px]'">
        <div class="banner" :class="banner.outside && 'outside'" data-testid="side-banner"><Lock :size="14" aria-hidden="true" /><span><b>{{ banner.lead }}</b> {{ banner.rest }}</span></div>
        <div v-if="first" class="mx-2.5 flex items-center gap-2 text-[13px] text-muted" data-testid="side-first-sending"><Spinner class="size-3.5" />Sending to {{ handle }}…</div>
        <div v-else-if="side.tab !== 'new'" class="mx-2.5 flex items-center gap-2 text-[13px] text-muted"><Spinner class="size-3.5" /></div>
        <p v-else class="mx-2.5 my-1 flex items-start gap-1.5 text-[12.5px] text-muted"><Info :size="13" class="mt-0.5 shrink-0" aria-hidden="true" />It's kept as your direct message with {{ handle }}, under Direct messages too.</p>
      </div>
    </div>
    <div :class="wide && 'mx-auto w-full max-w-[944px]'">
      <Composer :placeholder="`Message ${handle} privately…`" tone="private" :busy="!!first"
        :channel-id="side.tab === 'new' ? null : current?.channelId ?? null" :thread-id="side.tab === 'new' ? null : current?.threadId ?? null" @send="send">
        <template #top>
          <div class="flex min-w-0 px-2.5 pt-[7px] text-[12px]" data-testid="side-about-chip">
            <span class="chip"><Lock :size="11" aria-hidden="true" class="shrink-0" /><span class="truncate">{{ chip }}</span><span class="shrink-0 whitespace-nowrap">&nbsp;· #{{ channel?.name }}</span></span>
          </div>
        </template>
        <template #under><div class="under"><Lock :size="12" aria-hidden="true" />Only you see this</div></template>
      </Composer>
    </div>
  </div>
</template>
<style scoped>
.feed-priv { background: linear-gradient(var(--private-dim), var(--private-dim)), var(--panel-bg); }
.banner { margin: 0 10px 10px; display: flex; gap: 8px; align-items: flex-start; font-size: 12.5px; color: var(--muted); padding: 8px 10px; border-radius: var(--radius-btn); border: 1px dashed var(--private-line); }
.banner > svg { color: var(--private); margin-top: 2px; flex: none; }
.banner b { color: var(--text); font-weight: 500; }
.chip { display: inline-flex; align-items: center; gap: 5px; border-radius: 6px; padding: 1px 7px 1px 5px; background: var(--private-dim); border: 1px solid var(--private-line); color: var(--muted); min-width: 0; max-width: 100%; }
.chip svg { color: var(--private); }
.under { display: flex; gap: 5px; align-items: center; padding: 5px 8px 0; font-size: 12px; color: var(--muted); }
.under svg { color: var(--private); }
</style>
