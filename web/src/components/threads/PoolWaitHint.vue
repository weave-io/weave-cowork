<script setup lang="ts">
import { computed } from 'vue'
import { Clock } from 'lucide-vue-next'
import type { ThreadAgent } from '../../types'
import { poolWaits } from '../../threads'

// Above a thread's composer while a team agent's sandbox waits for its pool (offline) or can't come back: what happens to the next message.
const props = defineProps<{ agents: ThreadAgent[] }>()
const hint = computed(() => poolWaits(props.agents).hint)
</script>
<template>
  <p v-if="hint" class="mx-3 mt-0 mb-1.5 flex items-start gap-2 text-[12.5px] text-muted" data-testid="pool-wait-hint"><Clock :size="13" class="mt-[3px] shrink-0 text-idle-text" aria-hidden="true" />{{ hint }}</p>
</template>
