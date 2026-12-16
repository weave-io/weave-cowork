<script setup lang="ts">
import { computed, ref } from 'vue'
import { GitBranch, GitCommitHorizontal } from 'lucide-vue-next'
import { post } from '@/api'
import { loadCanvas } from '@/canvases'
import { memberById } from '@/store'
import { toast } from '@/toast'
import type { DocumentSource } from '@/canvas/document-kind'
import { Button } from '@/components/ui/button'

// A document from outside CoWork (writing together, slice 2: a repository's file on a branch). Over it, when its source changed outside since
// it was read: "Changed on rosa/split-payments at 11:05", the change (Show the change) and Bring it in, which makes that change in the document
// where its lines are now. Under it: Commit to branch (decision 12: the branch it came from, or the thread's own branch with a pull request
// into a default or protected one), which waits while a change outside isn't brought in; without the project's standing access it asks a lead,
// and a lead sees "Commit for Rosa".
const props = defineProps<{ canvasId: number; source: DocumentSource; editable: boolean; where: 'top' | 'foot' }>()
const showing = ref(false), busy = ref(false)
const outside = computed(() => props.source.outside ?? null)
const at = (ms: number | null | undefined) => ms ? new Date(ms).toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' }) : ''
const file = computed(() => props.source.path?.split('/').pop() ?? 'the file')
const requester = computed(() => props.source.requestedBy != null ? memberById(props.source.requestedBy)?.displayName.split(' ')[0] ?? 'someone' : null)
const commitLabel = computed(() => props.source.standing ? 'Commit to branch' : props.source.lead ? (requester.value ? `Commit for ${requester.value}` : 'Commit to branch') : 'Ask a lead to commit')

async function bringIn() {
  busy.value = true
  try {
    const r = await post<{ landed: number; missed: number }>(`/canvases/${props.canvasId}/source/bring-in`, {})
    toast(r.missed ? `Brought in ${r.landed} of ${r.landed + r.missed} changes: ${r.missed} touched lines written here too, so they're left for you.` : `Brought in the change on ${props.source.branch}`)
    showing.value = false
    void loadCanvas(props.canvasId, null, true)
  } catch (e) { toast(e instanceof Error ? e.message : 'Couldn\'t bring it in. Try again.') }
  finally { busy.value = false }
}
async function commit() {
  busy.value = true
  try {
    const r = await post<{ outcome: string; branch: string | null; commit: string | null; pullRequest: string | null; number: number | null }>(`/canvases/${props.canvasId}/source/commit`, {})
    toast(r.outcome === 'requested' ? 'Asked a lead to commit it: this project has no standing access to the repository.'
      : r.outcome === 'pull-request' ? `Committed ${r.commit?.slice(0, 7)} to ${r.branch} and opened pull request #${r.number} into ${props.source.branch}`
      : `Committed ${r.commit?.slice(0, 7)} to ${r.branch}`)
    void loadCanvas(props.canvasId, null, true)
  } catch (e) { toast(e instanceof Error ? e.message : 'Couldn\'t commit it. Try again.') }
  finally { busy.value = false }
}
</script>
<template>
  <div v-if="where === 'top' && outside" class="drift mb-2 shrink-0 rounded-[8px] border px-3 py-2 text-[12.5px]" role="status" data-testid="document-source-changed">
    <div class="flex flex-wrap items-center gap-x-2 gap-y-1">
      <b class="font-semibold text-idle-text">Changed on {{ source.branch }} at {{ at(outside.at) }}</b>
      <span class="text-muted">{{ outside.changes.length === 1 ? 'One change' : `${outside.changes.length} changes` }} to {{ file }} since it was read here.</span>
      <span class="ml-auto flex gap-1.5">
        <Button variant="ghost" size="sm" class="h-7 px-2.5 text-[12.5px]" data-testid="document-source-show" @click="showing = !showing">{{ showing ? 'Hide the change' : 'Show the change' }}</Button>
        <Button v-if="editable" size="sm" class="h-7 px-2.5 text-[12.5px]" :disabled="busy" data-testid="document-source-bring-in" @click="bringIn">Bring it in</Button>
      </span>
    </div>
    <div v-if="showing" class="mt-2 grid max-h-48 gap-1 overflow-auto rounded-[6px] bg-main-bg p-2 font-mono text-[12px]" data-testid="document-source-diff">
      <div v-for="(c, i) in outside.changes" :key="i">
        <div v-for="(l, j) in c.was" :key="'w' + j" class="del whitespace-pre-wrap">− {{ l }}</div>
        <div v-for="(l, j) in c.now" :key="'n' + j" class="add whitespace-pre-wrap">+ {{ l }}</div>
      </div>
    </div>
  </div>
  <template v-else-if="where === 'foot'">
    <span class="inline-flex items-center gap-1 whitespace-nowrap" data-testid="document-source-where"><GitBranch :size="12" />{{ source.branch }}</span>
    <span v-if="source.written" class="inline-flex items-center gap-1 whitespace-nowrap max-sm:hidden" data-testid="document-source-written">
      <GitCommitHorizontal :size="12" />{{ source.written.pullRequest ? `pull request into ${source.branch}` : `committed ${source.written.commit?.slice(0, 7)}` }} at {{ at(source.written.at) }}</span>
    <span v-if="requester && !source.lead" class="text-idle-text" data-testid="document-source-requested">{{ requester }} asked a lead to commit it</span>
    <Button v-if="editable" size="sm" class="h-7 px-2.5 text-[12.5px]" :disabled="busy || !!outside" :title="outside ? `Bring in the change on ${source.branch} first` : undefined"
      data-testid="document-source-commit" @click="commit">{{ commitLabel }}</Button>
  </template>
</template>
<style scoped>
.drift { border-color: color-mix(in srgb, var(--idle) 45%, var(--border)); background: color-mix(in srgb, var(--idle) 8%, transparent); }
.del { color: var(--error-text); }
.add { color: var(--running-text); }
</style>
