<script setup lang="ts">
import { computed } from 'vue'
import { useRouter } from 'vue-router'
import { Archive, ChevronDown, ChevronRight, Hash, Lock, MessageCircleQuestion } from 'lucide-vue-next'
import { store, foldThreads } from '../../store'
import { navOpen } from '../../layout'
import { threadPath, threadsPath, threadState } from '../../threads'
import type { Channel, ThreadSummary } from '../../types'
import ThreadDot from './ThreadDot.vue'

// A text channel in the list, with its threads under it (brief 8), in the refresh's session list B: a channel with something unread is in
// full colour with a blue dot, and shows a number only where someone mentioned you. Its threads, the most recently active first: the status
// in a fixed slot (ThreadDot), the title, and who's in it and how many replies are unread on hover. At most five, then "All threads". The
// chevron folds them away, remembered per channel. Archived threads are never in it: an "Archived" row with how many opens them (thread archive).
const props = defineProps<{ channel: Channel; active: boolean; activeThread: number | null }>()
const emit = defineEmits<{ go: [id: number] }>()
const router = useRouter()
// a forum lists its posts on its own page, not under it here
const entry = computed(() => props.channel.kind === 'forum' ? undefined : store.threadList[props.channel.id])
const threads = computed(() => entry.value?.threads ?? [])
const folded = computed(() => store.folded.includes(props.channel.id))
const hidden = computed(() => (entry.value?.total ?? 0) - threads.value.length)
const archived = computed(() => entry.value?.archived ?? 0)
const any = computed(() => (entry.value?.total ?? 0) + archived.value > 0)
const unread = computed(() => store.unread.channels[String(props.channel.id)] ?? 0)
const mentions = computed(() => store.unread.mentionsIn?.[String(props.channel.id)] ?? 0)
const go = (path: string) => { navOpen.value = false; router.push(path) }
const hover = (t: ThreadSummary) => `${t.title} · ${threadState(t.status, store.meId).label}${t.agents.length ? ` · ${t.agents.map(a => '@' + a.handle).join(', ')}` : ''}${t.unread > 0 ? ` · ${t.unread} unread` : ''}`
</script>
<template>
  <div class="relative">
    <button type="button" class="chan" :class="{ active: active && activeThread == null, unread: unread > 0, 'has-fold': any }" :data-channel="channel.name" :data-kind="channel.kind"
      :aria-current="active ? 'true' : undefined" @click="emit('go', channel.id)">
      <MessageCircleQuestion v-if="channel.kind === 'forum'" :size="14" class="shrink-0" aria-label="Forum" /><Lock v-else-if="channel.isPrivate" :size="14" class="shrink-0" aria-label="Private" /><Hash v-else :size="14" class="shrink-0" aria-hidden="true" />
      <span class="truncate">{{ channel.name }}</span>
      <span v-if="mentions > 0" class="count" data-testid="mention-badge" :aria-label="`${mentions} ${mentions === 1 ? 'mention' : 'mentions'} of you`">{{ mentions > 99 ? '99+' : mentions }}</span>
      <span v-else-if="unread > 0" class="unread-dot" role="img" data-testid="unread-badge" :data-count="unread" :aria-label="`${unread} unread`" />
    </button>
    <button v-if="any" type="button" class="fold" :aria-expanded="!folded" :aria-label="`${folded ? 'Show' : 'Hide'} threads in ${channel.name}`" :title="folded ? 'Show threads' : 'Hide threads'"
      :data-fold="channel.name" @click="foldThreads(channel.id)">
      <ChevronRight v-if="folded" :size="14" aria-hidden="true" /><ChevronDown v-else :size="14" aria-hidden="true" />
    </button>
  </div>
  <!-- Discord's way: each thread its own row under its channel, joined to it by a thin └ line; the open one highlighted like an open channel -->
  <ul v-if="any && !folded" class="m-0 mb-1 list-none p-0" :data-threads="channel.name">
    <li v-for="(t, i) in threads" :key="t.rootId" class="branch" :class="{ last: i === threads.length - 1 }">
      <button type="button" class="thr" :class="{ active: activeThread === t.rootId, unread: t.unread > 0 }" :title="hover(t)" :data-thread="t.rootId" :data-thread-title="t.title"
        :aria-current="activeThread === t.rootId ? 'page' : undefined" data-testid="thread-row" @click="go(threadPath(channel.id, t.rootId))">
        <ThreadDot :status="t.status" :unread="t.unread" />
        <span class="min-w-0 flex-1 truncate" data-testid="thread-row-title">{{ t.title }}</span>
        <span v-if="t.unread > 0" class="sr-only" data-testid="thread-unread" :data-count="t.unread">{{ t.unread }} unread</span>
      </button>
    </li>
    <li v-if="entry?.total">
      <button type="button" class="thr more" data-testid="all-threads" @click="go(threadsPath(channel.id))">
        All threads<span v-if="hidden > 0" class="text-muted"> · {{ hidden }} more</span>
      </button>
    </li>
    <li v-if="archived > 0">
      <button type="button" class="thr more" data-testid="archived-threads" :data-count="archived" @click="go(`${threadsPath(channel.id)}?show=archived`)">
        <Archive :size="12" aria-hidden="true" />Archived<span class="ml-auto text-muted">{{ archived }}</span>
      </button>
    </li>
  </ul>
</template>
<style scoped>
/* session list B: one weight, quiet until something is unread; the open row is a neutral tint */
.chan { width: 100%; min-width: 0; min-height: 32px; display: flex; align-items: center; gap: 8px; padding: 0 10px; margin: 1px 0; border: 0; border-radius: var(--radius-btn); background: transparent; color: var(--muted); text-align: left; cursor: pointer; font-size: 13px; line-height: 20px; transition: background var(--transition), color var(--transition); }
.chan:hover { background: color-mix(in srgb, var(--text) 5%, transparent); color: var(--text); }
.chan.active { background: color-mix(in srgb, var(--text) 8%, transparent); color: var(--text); font-weight: 500; }
.chan svg { color: var(--muted); }
.chan.unread { color: var(--text); font-weight: 500; }
.chan.has-fold { padding-right: 32px; }
.count { margin-left: auto; min-width: 18px; height: 18px; padding: 0 5px; border-radius: 9px; background: var(--accent); color: var(--accent-foreground, #fff); font-size: 11px; font-weight: 600; line-height: 18px; text-align: center; }
.unread-dot { margin-left: auto; width: 7px; height: 7px; flex: none; border-radius: 999px; background: var(--complete); }
.has-fold .count, .has-fold .unread-dot { margin-right: 2px; }
.fold { position: absolute; right: 4px; top: 50%; transform: translateY(-50%); display: grid; place-items: center; width: 24px; height: 24px; border: 0; border-radius: 6px; background: transparent; color: var(--muted); cursor: pointer; opacity: 0; transition: opacity var(--transition); }
.relative:hover .fold, .fold:focus-visible, .fold[aria-expanded=false] { opacity: 1; }
.fold:hover { background: color-mix(in srgb, var(--text) 7%, transparent); color: var(--text); }
/* a thread's row starts where the channel's name does; its └ comes down from the channel's # (centred 17px in) */
.branch { position: relative; }
.branch::before { content: ""; position: absolute; left: 17px; top: -3px; height: calc(50% + 3px); width: 9px; border-left: 1px solid var(--thread-line); border-bottom: 1px solid var(--thread-line); border-bottom-left-radius: 7px; pointer-events: none; }
.branch:not(.last)::after { content: ""; position: absolute; left: 17px; top: calc(50% - 8px); bottom: 0; border-left: 1px solid var(--thread-line); pointer-events: none; }
ul { --thread-line: color-mix(in srgb, var(--muted) 35%, transparent); }
.thr { width: calc(100% - 30px); min-width: 0; min-height: 28px; display: flex; align-items: center; gap: 6px; padding: 0 8px 0 4px; margin: 0 0 0 30px; border: 0; border-radius: var(--radius-btn); background: transparent; color: var(--muted); text-align: left; cursor: pointer; font-size: 13px; line-height: 20px; transition: background var(--transition), color var(--transition); }
.thr:hover { background: color-mix(in srgb, var(--text) 5%, transparent); color: var(--text); }
.thr.active { background: color-mix(in srgb, var(--text) 8%, transparent); color: var(--text); font-weight: 500; }
.thr.unread { color: var(--text); }
.thr.more { min-height: 24px; padding-left: 8px; font-size: 12px; color: var(--muted); }
.thr.more:hover { color: var(--text); }
@media (max-width: 767px) { .thr { min-height: 34px; } .chan { min-height: 38px; } .fold { opacity: 1; } }
</style>
