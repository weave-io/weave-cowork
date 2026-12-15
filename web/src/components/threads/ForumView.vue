<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { MessageCircleQuestion, Menu, Plus, ArrowDownUp, MessageSquare } from 'lucide-vue-next'
import { get, post, ApiError } from '../../api'
import { store, memberById } from '../../store'
import { isPhone, navOpen } from '../../layout'
import { threadPath, threadState } from '../../threads'
import type { Channel, ThreadSummary } from '../../types'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Textarea } from '@/components/ui/textarea'
import { EmptyState } from '@/components/ui/empty-state'
import { ErrorNote } from '@/components/ui/error-note'
import { RelativeTime } from '@/components/ui/relative-time'
import AppDialog from '../AppDialog.vue'
import MemberAvatar from '../MemberAvatar.vue'
import ThreadDot from './ThreadDot.vue'

// A forum channel (everyday conversation, slice 11): one post per question, each a thread with a title and tags, the most recently active
// first (or the newest), filtered by tag. An agent may answer every new post first.
const props = defineProps<{ channel: Channel }>()
const router = useRouter()
const posts = ref<ThreadSummary[]>([]), loaded = ref(false)
const tag = ref<string | null>(null), sort = ref<'activity' | 'newest'>('activity')
async function load() { try { posts.value = await get<ThreadSummary[]>(`/channels/${props.channel.id}/threads?filter=all`) } catch { posts.value = [] } loaded.value = true }
onMounted(load)
watch(() => [store.viewsVersion, store.threadList[props.channel.id]?.threads.map(t => t.lastAt).join()], load)
const shown = computed(() => posts.value.filter(p => tag.value == null || (p.tags ?? []).includes(tag.value))
  .sort((a, b) => sort.value === 'activity' ? b.lastAt - a.lastAt : b.createdAt - a.createdAt))
const answerer = computed(() => props.channel.answeredBy != null ? memberById(props.channel.answeredBy) : null)

const writing = ref(false), title = ref(''), body = ref(''), picked = ref<string[]>([]), error = ref(''), busy = ref(false)
const open = () => { writing.value = true; title.value = ''; body.value = ''; picked.value = []; error.value = '' }
const toggle = (t: string) => { picked.value = picked.value.includes(t) ? picked.value.filter(x => x !== t) : [...picked.value, t]; error.value = '' }
async function submit() {
  busy.value = true; error.value = ''
  try {
    const p = await post<{ id: number }>(`/channels/${props.channel.id}/posts`, { body: body.value, title: title.value, tags: picked.value })
    writing.value = false; tag.value = null; sort.value = 'activity'; await load()
    router.push(threadPath(props.channel.id, p.id))
  } catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' } finally { busy.value = false }
}
</script>
<template>
  <main class="flex min-h-0 min-w-0 flex-1 flex-col" data-testid="forum-view">
    <header class="flex h-12 shrink-0 items-center gap-2.5 border-b border-border px-3 sm:px-4">
      <Button v-if="isPhone" variant="toolbar-icon" size="toolbar-lg" aria-label="Open menu" data-testid="phone-menu" @click="navOpen = true"><Menu :size="18" /></Button>
      <h2 class="m-0 flex items-center gap-1.5 text-[14px] font-medium whitespace-nowrap" data-testid="channel-title"><MessageCircleQuestion :size="16" class="text-muted" aria-hidden="true" />{{ channel.name }}</h2>
      <span v-if="channel.topic && !isPhone" class="truncate text-[13px] text-muted">{{ channel.topic }}</span>
      <Button size="sm" class="ml-auto h-7 gap-1 px-2.5 text-[12.5px]" data-testid="forum-new-post" @click="open"><Plus :size="14" />New post</Button>
    </header>
    <div class="thin-scrollbar min-h-0 flex-1 overflow-auto">
      <div class="mx-auto max-w-[820px] px-3 pt-3.5 pb-6 sm:px-[18px]">
        <div v-if="answerer" class="mb-3 flex items-center gap-2.5 rounded-card border border-border px-2.5 py-2 text-[13px] text-muted" data-testid="forum-answered-by">
          <MemberAvatar :member="answerer" size="sm" />
          <span><b class="font-medium text-text">{{ answerer.displayName }} answers every new post first</b>, in the post's own thread, and may tag it from this list.{{ answerer.ownerId == null ? ' Its asks go to whoever posted.' : '' }}</span>
        </div>
        <div class="mb-2.5 flex flex-wrap items-center gap-1.5">
          <button type="button" class="tag-chip" :class="tag == null && 'on'" data-tag="all" @click="tag = null">All</button>
          <button v-for="t in channel.tags ?? []" :key="t" type="button" class="tag-chip" :class="tag === t && 'on'" :data-tag="t" @click="tag = tag === t ? null : t">{{ t }}</button>
          <Button variant="toolbar-icon" size="sm" class="ml-auto h-7 gap-1 px-2 text-[12.5px] font-normal" data-testid="forum-sort" @click="sort = sort === 'activity' ? 'newest' : 'activity'"><ArrowDownUp :size="13" />{{ sort === 'activity' ? 'Latest activity' : 'Newest' }}</Button>
        </div>
        <button v-for="p in shown" :key="p.rootId" type="button" class="mb-2 grid w-full cursor-pointer grid-cols-[minmax(0,1fr)_auto] gap-x-3.5 gap-y-1 rounded-card border border-border bg-panel-bg px-3 py-2.5 text-left text-text transition-colors hover:border-border-strong max-sm:grid-cols-1"
          :data-forum-post="p.rootId" @click="router.push(threadPath(channel.id, p.rootId))">
          <span class="text-[14px] font-semibold break-words">{{ p.title }}</span>
          <span class="row-span-2 flex flex-col items-end gap-1 text-[12px] whitespace-nowrap text-muted max-sm:row-span-1 max-sm:flex-row max-sm:items-center max-sm:gap-2">
            <span class="inline-flex items-center gap-1.5"><ThreadDot :status="p.status" />{{ threadState(p.status, store.meId).label }}</span>
            <span class="inline-flex items-center gap-1"><MessageSquare :size="12" aria-hidden="true" />{{ p.replies }} · <RelativeTime :at="p.lastAt" compact /></span>
          </span>
          <span class="flex flex-wrap items-center gap-1.5 text-[12.5px] text-muted">
            <span v-for="t in p.tags ?? []" :key="t" class="tag-chip static">{{ t }}</span>
            <span>· {{ memberById(p.startedBy)?.displayName }}</span>
          </span>
        </button>
        <EmptyState v-if="loaded && !shown.length" :icon="MessageCircleQuestion" :title="tag ? `No posts tagged ${tag}` : 'No posts yet'" :description="tag ? 'Be the first: New post.' : 'Ask a question with New post: one post per question.'" />
      </div>
    </div>
    <AppDialog v-if="writing" :title="`New post in ${channel.name}`" :description="answerer ? `One question per post. ${answerer.displayName} answers first; anyone can join in.` : 'One question per post; anyone can join in.'" @close="writing = false">
      <form class="grid gap-3" @submit.prevent="submit">
        <label class="grid gap-1 text-[12.5px]"><span class="font-medium text-muted">Title</span><Input v-model="title" placeholder="What do you want to know?" data-testid="forum-title" /></label>
        <label class="grid gap-1 text-[12.5px]"><span class="font-medium text-muted">Details</span><Textarea v-model="body" placeholder="What you tried, links" data-testid="forum-body" /></label>
        <div v-if="channel.tags?.length" class="grid gap-1 text-[12.5px]"><span class="font-medium text-muted">Tags · at least one</span>
          <div class="flex flex-wrap gap-1.5"><button v-for="t in channel.tags" :key="t" type="button" class="tag-chip" :class="picked.includes(t) && 'on'" :aria-pressed="picked.includes(t)" :data-pick="t" @click="toggle(t)">{{ t }}</button></div>
        </div>
        <ErrorNote v-if="error" :message="error" compact data-testid="forum-error" />
      </form>
      <template #footer><Button variant="ghost" @click="writing = false">Cancel</Button><Button :disabled="busy" data-testid="forum-post" @click="submit">Post</Button></template>
    </AppDialog>
  </main>
</template>
<style scoped>
.tag-chip { display: inline-flex; align-items: center; height: 22px; padding: 0 8px; border-radius: 999px; border: 1px solid var(--border-strong); background: transparent; color: var(--faint, var(--muted)); font-size: 12px; cursor: pointer; }
.tag-chip.on { background: var(--accent-dim); color: var(--accent-text); border-color: transparent; }
.tag-chip.static { cursor: inherit; height: 20px; font-size: 11.5px; }
</style>
