<script setup lang="ts">
import { computed } from 'vue'
import { store } from '../../store'
import { threadState } from '../../threads'
import type { ThreadStatus } from '../../types'

// A thread's status in its row's fixed 16px slot (the refresh's session list B), with its words on hover and for screen readers. Only what
// needs you is marked: working (the live line's glyph), starting, waiting for you (amber ?), waiting for someone else (an amber ring), a lost
// sandbox (red !). A thread that's done, archived or idle leaves the slot empty, unless it has replies you haven't read: then a blue dot.
const props = defineProps<{ status?: ThreadStatus | null; unread?: number }>()
const st = computed(() => threadState(props.status, store.meId))
const quiet = computed(() => st.value.dot === 'done' || st.value.dot === 'archived' || st.value.dot === 'idle')
const label = computed(() => props.unread ? `${st.value.label}, ${props.unread} unread` : st.value.label)
</script>
<template>
  <span class="slot" role="img" :aria-label="label" :title="label" data-testid="thread-dot" :data-state="st.dot">
    <span v-if="st.dot === 'working' || st.dot === 'starting'" class="live-glyph" :class="st.dot === 'starting' && 'starting'" aria-hidden="true"><i /><i /><i /><i /></span>
    <span v-else-if="st.dot === 'waiting-you'" class="mark waiting" aria-hidden="true">?</span>
    <span v-else-if="st.dot === 'waiting'" class="ring" aria-hidden="true" />
    <span v-else-if="st.dot === 'lost'" class="mark lost" aria-hidden="true">!</span>
    <span v-else-if="quiet && unread" class="unread-dot" aria-hidden="true" />
  </span>
</template>
<style scoped>
.slot { width: 16px; height: 16px; flex: none; display: grid; place-items: center; }
.live-glyph.starting { color: var(--queued); }
.mark { width: 14px; height: 14px; border-radius: 999px; display: grid; place-items: center; font-size: 10px; font-weight: 700; line-height: 1; }
.mark.waiting { background: color-mix(in srgb, var(--idle) 20%, transparent); color: var(--idle-text); }
.mark.lost { background: color-mix(in srgb, var(--error) 18%, transparent); color: var(--error-text); }
.ring { width: 8px; height: 8px; border-radius: 999px; border: 1.5px solid var(--idle); }
.unread-dot { width: 7px; height: 7px; border-radius: 999px; background: var(--complete); }
</style>
