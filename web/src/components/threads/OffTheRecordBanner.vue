<script setup lang="ts">
import { computed, ref } from 'vue'
import { Ghost } from 'lucide-vue-next'
import { memberById, store } from '../../store'
import { offTheRecordLine, setOffTheRecord } from '../../memory'
import { toast } from '../../toast'
import type { ThreadState } from '../../types'
import { Button } from '@/components/ui/button'

// Off the record (memory, slice 3; step 8 of mockups/cowork/memory.html): at the top of a thread whose starter or a lead turned memory off, for
// everyone who sees it. Agents still start with what they know; nothing new is kept from here. Whoever may turns it back on from here or the ⋯.
const props = defineProps<{ thread: ThreadState }>()
const off = computed(() => props.thread.summary?.offTheRecord ?? null)
const line = computed(() => off.value ? offTheRecordLine(memberById(off.value.by)?.displayName.split(' ')[0] ?? null, off.value.by === store.meId) : '')
const busy = ref(false)
async function backOn() {
  if (busy.value) return
  busy.value = true
  try {
    const s = await setOffTheRecord(props.thread.rootId, false)
    if (store.feed.thread?.rootId === props.thread.rootId) store.feed.thread.summary = { ...s, unread: store.feed.thread.summary?.unread ?? 0 }
  } catch (e) { toast(e instanceof Error ? e.message : 'Try again.') } finally { busy.value = false }
}
</script>
<template>
  <div v-if="off" class="mx-2.5 mb-2.5 flex flex-wrap items-center gap-2.5 rounded-card border border-border bg-card-bg px-3 py-2 text-[13px]" data-testid="off-the-record-banner">
    <Ghost :size="16" class="shrink-0 text-muted" aria-hidden="true" />
    <span class="min-w-[200px] flex-1"><b class="font-semibold">Off the record.</b> {{ line }}</span>
    <Button v-if="thread.canGoOffTheRecord && !thread.summary?.archived" size="sm" variant="outline" class="h-7 px-2.5 text-xs" :disabled="busy" data-testid="off-the-record-back-on" @click="backOn">Turn memory back on</Button>
  </div>
</template>
