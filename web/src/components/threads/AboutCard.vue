<script setup lang="ts">
import { computed } from 'vue'
import { useRouter } from 'vue-router'
import { Lock } from 'lucide-vue-next'
import { authorById, store } from '../../store'
import { aboutThread, excerpt, openAbout } from '../../sideConversations'

// A side conversation's first message says what it's about (side conversations, slice 3): the post it was started from in which thread, and how
// that post starts; "Open the thread" goes to it (beside it: the Thread tab, lit). A thread the person can't see any more says only that.
const props = defineProps<{ about: { threadId: number; postId: number | null } }>()
const router = useRouter()
const t = computed(() => aboutThread(props.about.threadId))
const post = computed(() => t.value && t.value !== 'gone' && props.about.postId != null ? t.value.posts.find(p => p.id === props.about.postId) ?? null : null)
const who = computed(() => post.value ? authorById(post.value.authorId) : null)
const label = computed(() => !post.value ? null : post.value.authorId === store.meId ? 'your message'
  : `${who.value?.kind === 'agent' ? (who.value as any).handle : who.value?.displayName ?? 'someone'}'s message`)
const channel = computed(() => t.value && t.value !== 'gone' ? store.channels.find(c => c.id === (t.value as any).channelId)?.name ?? '' : '')
</script>
<template>
  <div class="about" data-testid="about-card">
    <span class="flex items-start gap-1.5">
      <Lock :size="12" class="mt-[3px] shrink-0" aria-hidden="true" />
      <span v-if="t === 'gone'" class="min-w-0 flex-1">About a thread you can't see any more</span>
      <span v-else-if="t" class="min-w-0 flex-1">About <b>{{ label ? `${label} in` : '' }} “{{ t.title }}”</b> in #{{ channel }} ·
        <button type="button" class="go" data-testid="about-open-thread" @click="openAbout(router, about.threadId, about.postId)">Open the thread</button></span>
      <span v-else class="min-w-0 flex-1">About a thread…</span>
    </span>
    <span v-if="post" class="quote"><b>{{ who?.displayName ?? 'Someone' }}:</b> {{ excerpt(post.body, 200) }}</span>
  </div>
</template>
<style scoped>
.about { display: grid; gap: 3px; border-left: 3px solid var(--private-line); padding: 4px 0 4px 10px; margin: 4px 0 6px; font-size: 12.5px; color: var(--muted); max-width: 560px; }
.about b { color: var(--text); font-weight: 500; }
.about svg { color: var(--private); }
.quote { font-size: 13px; overflow: hidden; display: -webkit-box; -webkit-line-clamp: 2; -webkit-box-orient: vertical; }
.go { border: 0; background: none; color: var(--accent-text); cursor: pointer; padding: 0; font-size: 12.5px; font-weight: 500; }
.go:hover { text-decoration: underline; }
</style>
