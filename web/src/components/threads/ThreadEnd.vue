<script setup lang="ts">
import { computed, ref } from 'vue'
import { RouterLink } from 'vue-router'
import { Archive, ArrowRight, CircleCheck } from 'lucide-vue-next'
import { ApiError, post } from '../../api'
import { openModal, store } from '../../store'
import { doneBanner, threadPath, whatArchivingFrees } from '../../threads'
import type { ThreadState, ThreadSummary } from '../../types'
import { AlertDialog, AlertDialogContent, AlertDialogDescription, AlertDialogFooter, AlertDialogHeader, AlertDialogTitle } from '@/components/ui/alert-dialog'
import { Button } from '@/components/ui/button'
import { ErrorNote } from '@/components/ui/error-note'
import { Spinner } from '@/components/ui/spinner'

// Where a thread's composer is, at its end (thread archive, mockups/cowork/thread-lifecycle.html, proposal B steps 2 to 4). A done thread has a
// line above the composer: when it's archived unless someone replies, and Archive for whoever started it, answers for its agents or leads the
// project, which asks first, saying what goes and what stays. An archived thread has no composer: a note says it's archived and its history stays,
// with Continue in a new thread (step 6) for anyone who may post in its channel, and the threads that continue it.
const props = defineProps<{ thread: ThreadState }>()
const archived = computed(() => props.thread.summary?.archived ?? null)
const banner = computed(() => doneBanner(props.thread.summary))
const asking = ref(false), busy = ref(false), error = ref('')
const frees = computed(() => whatArchivingFrees(props.thread.agents))
function continueIt() {
  const s = props.thread.summary
  const outcome = props.thread.replies.find(r => r.kind === 'outcome' && r.id === s?.status?.outcomePostId)
  openModal('continue-thread', { threadId: props.thread.rootId, channelId: props.thread.root.channelId, title: s?.title ?? '', outcome: outcome?.meta?.summary ?? s?.status?.outcome ?? null,
    branch: outcome?.meta?.branch?.name ?? null })
}
async function archive() {
  busy.value = true; error.value = ''
  try {
    const s: ThreadSummary = await post(`/threads/${props.thread.rootId}/archive`)
    if (store.feed.thread?.rootId === props.thread.rootId) store.feed.thread.summary = { ...s, unread: 0 }
    asking.value = false
  } catch (e) { error.value = e instanceof ApiError ? e.message : 'It wasn’t archived. Try again.' }
  finally { busy.value = false }
}
</script>
<template>
  <div v-if="archived" class="mx-3 mt-1.5 mb-3 flex flex-wrap items-center gap-2.5 rounded-composer border border-dashed border-border-strong px-3 py-2.5 text-[13px] text-muted" data-testid="archived-note">
    <Archive :size="14" class="shrink-0" aria-hidden="true" /><span class="min-w-[180px] flex-1">Archived. Its history stays here and in search.</span>
    <Button variant="outline" size="sm" class="h-7 text-[12.5px] text-text" data-testid="continue-thread-open" @click="continueIt"><ArrowRight :size="13" />Continue in a new thread</Button>
    <span v-if="archived && thread.summary?.continuedIn?.length" class="basis-full text-[12.5px]" data-testid="continued-in">Continued in
      <template v-for="(n, i) in thread.summary.continuedIn" :key="n.rootId"><template v-if="i > 0">, </template><RouterLink :to="threadPath(thread.root.channelId, n.rootId)" class="font-medium text-accent-text hover:underline">“{{ n.title }}”</RouterLink></template>
    </span>
  </div>
  <template v-else>
    <div v-if="banner" class="done-banner mx-3 mt-0 mb-1.5 flex flex-wrap items-center gap-2.5 rounded-card border bg-card-bg px-3 py-2 text-[13px]" data-testid="done-banner">
      <CircleCheck :size="15" class="shrink-0 text-complete-text" aria-hidden="true" />
      <span class="min-w-[200px] flex-1 text-muted"><b class="font-semibold text-text">Done.</b> {{ banner }}</span>
      <Button v-if="thread.canArchive" variant="outline" size="sm" class="h-7 text-[12.5px]" data-testid="archive-thread" @click="error = ''; asking = true"><Archive :size="13" />Archive</Button>
    </div>
    <slot />
  </template>
  <AlertDialog :open="asking" @update:open="v => { if (!busy) asking = v }">
    <AlertDialogContent data-testid="archive-dialog">
      <AlertDialogHeader>
        <AlertDialogTitle>Archive “{{ thread.summary?.title }}”?</AlertDialogTitle>
        <AlertDialogDescription>It leaves the channel’s list and nobody can post in it again. Its history stays: search, agents and anyone who could see it still find it.</AlertDialogDescription>
      </AlertDialogHeader>
      <ul v-if="frees.length" class="m-0 grid gap-1.5 pl-5 text-[13px]" data-testid="archive-frees">
        <li v-for="line in frees" :key="line">{{ line }}</li>
      </ul>
      <ErrorNote v-if="error" :message="error" data-testid="archive-error" />
      <AlertDialogFooter>
        <Button type="button" variant="outline" :disabled="busy" data-testid="archive-cancel" @click="asking = false">Cancel</Button>
        <Button type="button" :disabled="busy" :aria-busy="busy || undefined" data-testid="archive-confirm" @click="archive"><Spinner v-if="busy" size="sm" /><Archive v-else :size="14" />{{ busy ? 'Archiving…' : 'Archive' }}</Button>
      </AlertDialogFooter>
    </AlertDialogContent>
  </AlertDialog>
</template>
<style scoped>
.done-banner { border-color: color-mix(in srgb, var(--complete) 35%, var(--border)); }
</style>
