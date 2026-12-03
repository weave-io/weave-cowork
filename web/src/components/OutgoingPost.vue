<script setup lang="ts">
import { computed } from 'vue'
import { AlertCircle } from 'lucide-vue-next'
import { me, handles } from '../store'
import { renderBody } from '../render'
import { formatTime } from '@/lib/format'
import { discard, editAgain, retry, type Outgoing } from '../sending'
import MemberAvatar from './MemberAvatar.vue'
import type { Post } from '../types'

// One of this person's messages the server doesn't have yet (sending.ts): drawn like a post (PostItem's text row), dimmed while it is on its
// way and saying "Sending…" after a second; one that didn't send says why, with "Try again" and "Delete" (or "Edit" when the server refused it).
// onSent: the server's post once Try again sends it (a callback, not an event: the message is gone, and this component with it, by then)
const props = defineProps<{ message: Outgoing; onSent?: (p: Post) => void }>()
async function tryAgain() {
  const done = props.onSent
  const p = await retry(props.message.clientId)
  if (p) done?.(p)
}
const html = computed(() => renderBody(props.message.body, handles.value))
const time = computed(() => formatTime(props.message.createdAt))
const failed = computed(() => props.message.state !== 'sending')
const link = 'cursor-pointer border-0 bg-transparent p-0 text-[12.5px] font-semibold underline underline-offset-2'
</script>

<template>
  <div class="relative grid grid-cols-[32px_minmax(0,1fr)] gap-3 rounded-btn px-2.5 py-1.5" :class="failed && 'bg-error/6 shadow-[inset_2px_0_0_var(--error)]'"
    data-testid="outgoing-post" :data-state="message.state">
    <MemberAvatar :member="me" class="mt-0.5" />
    <div class="min-w-0">
      <div class="flex flex-wrap items-baseline gap-[7px]">
        <b class="text-[13.5px] font-semibold">{{ me?.displayName ?? 'You' }}</b>
        <span class="text-xs text-muted">{{ time }}</span>
      </div>
      <div class="body" :class="message.state === 'sending' && 'opacity-55'" v-html="html" />
      <div v-if="message.state === 'sending' && message.slow" class="pulse mt-0.5 text-[12.5px] text-muted" data-testid="outgoing-sending">Sending…</div>
      <div v-else-if="failed" class="mt-0.5 flex flex-wrap items-center gap-x-2 gap-y-0.5 text-[12.5px] text-error-text" role="alert" data-testid="outgoing-failed">
        <span class="inline-flex items-center gap-1.5"><AlertCircle :size="14" class="shrink-0" aria-hidden="true" />
          <template v-if="message.state === 'refused'">Didn't send: {{ message.reason }}</template><template v-else>Didn't send. {{ message.reason }}</template></span>
        <span class="inline-flex gap-2.5 whitespace-nowrap">
          <button v-if="message.state === 'refused'" :class="[link, 'text-accent-text decoration-accent-text/45']" data-testid="outgoing-edit" @click="editAgain(message.clientId)">Edit</button>
          <button v-else :class="[link, 'text-accent-text decoration-accent-text/45']" data-testid="outgoing-retry" @click="tryAgain">Try again</button>
          <button :class="[link, 'text-muted decoration-muted/45']" data-testid="outgoing-delete" @click="discard(message.clientId)">Delete</button>
        </span>
      </div>
    </div>
  </div>
</template>
