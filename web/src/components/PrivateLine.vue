<script setup lang="ts">
import { Check, EyeOff, Plug, X } from 'lucide-vue-next'
import { post } from '../api'
import { store, loadPrivateLines } from '../store'
import type { PrivateLine } from '../refusals'

// Under a person's own post, where an agent they mentioned didn't take it: why, and who has been asked to fix it (or who did). Only they see it
// (decided 12 December 2026); closing it is theirs too.
const props = defineProps<{ line: PrivateLine }>()
async function close() {
  store.privateLines = store.privateLines.filter(l => l.id !== props.line.id)
  await post(`/private-lines/${props.line.id}/close`).catch(() => loadPrivateLines())
}
</script>

<template>
  <div class="private-line my-1 ml-[54px] mr-3 flex max-w-[640px] items-start gap-2 rounded-btn px-2.5 py-1.5 text-[12.5px] text-muted max-sm:ml-2"
    :class="line.fixed ? 'is-fixed' : 'is-open'" :data-post="line.postId" :data-reason="line.reason" data-testid="private-line">
    <Check v-if="line.fixed" :size="13" class="mt-0.5 shrink-0 text-running-text" aria-hidden="true" />
    <Plug v-else-if="line.reason === 'runner'" :size="13" class="mt-0.5 shrink-0 text-idle-text" aria-hidden="true" />
    <EyeOff v-else :size="13" class="mt-0.5 shrink-0 text-idle-text" aria-hidden="true" />
    <span class="min-w-0 flex-1">
      <span class="block text-[11px] font-semibold tracking-[0.04em] uppercase">Only you can see this</span>
      <template v-if="line.fixed"><span class="text-text" data-testid="private-line-fixed">{{ line.fixed }}</span> Mention it again to ask.</template>
      <template v-else><span class="text-text" data-testid="private-line-says">{{ line.says }}</span> <span data-testid="private-line-asked">{{ line.asked }}</span></template>
    </span>
    <button type="button" class="-m-0.5 shrink-0 cursor-pointer rounded-[5px] border-0 bg-transparent p-0.5 text-muted transition-colors hover:bg-text/6 hover:text-text" aria-label="Close" title="Close" data-testid="private-line-close" @click="close"><X :size="13" /></button>
  </div>
</template>

<style scoped>
.private-line.is-open { background: color-mix(in srgb, var(--idle) 8%, transparent); }
.private-line.is-fixed { background: color-mix(in srgb, var(--running) 9%, transparent); }
</style>
