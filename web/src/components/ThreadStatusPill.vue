<script setup lang="ts">
import { computed } from 'vue'
import { store } from '../store'
import type { ThreadStatus } from '../types'

// Where a thread's work stands: starting, working, waiting for someone (you, when it's yours to answer) or for a pool, done, sandbox lost, archived.
// A pill in All threads and search; plain words in its status colour on a post's thread line.
const props = defineProps<{ status?: ThreadStatus | null; plain?: boolean }>()
const label = computed(() => {
  const s = props.status; if (!s) return ''
  if (s.state === 'waiting') return s.waitingForId === store.meId ? 'waiting for you' : `waiting for ${s.waitingFor ?? 'someone'}`
  if (s.state === 'lost') return 'sandbox lost'
  return s.state
})
</script>
<template>
  <span v-if="status && plain" class="status-text" :class="status.state" data-testid="thread-status" :data-state="status.state">· {{ label }}</span>
  <span v-else-if="status" class="status-pill" :class="[status.state, status.state === 'working' && 'pulse']" data-testid="thread-status" :data-state="status.state">{{ label }}</span>
</template>
