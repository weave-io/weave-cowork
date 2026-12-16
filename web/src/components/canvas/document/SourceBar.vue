<script setup lang="ts">
import { computed, ref } from 'vue'
import { ExternalLink, GitBranch, GitCommitHorizontal } from 'lucide-vue-next'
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
// a repository's file, or an issue or a page in a service: the words differ ("on rosa/split-payments", "in Linear"; Commit to branch, Save to Linear)
const repo = computed(() => props.source.kind === 'repository')
const file = computed(() => repo.value ? props.source.path?.split('/').pop() ?? 'the file' : props.source.id ?? 'it')
const place = computed(() => repo.value ? `on ${props.source.branch}` : `in ${props.source.serviceName ?? props.source.service}`)
const requester = computed(() => props.source.requestedBy != null ? memberById(props.source.requestedBy)?.displayName.split(' ')[0] ?? 'someone' : null)
const verb = computed(() => repo.value ? 'Commit' : 'Save')
const target = computed(() => repo.value ? 'to branch' : `to ${props.source.serviceName ?? props.source.service}`)
const commitLabel = computed(() => props.source.standing ? `${verb.value} ${target.value}` : props.source.lead ? (requester.value ? `${verb.value} for ${requester.value}` : `${verb.value} ${target.value}`) : `Ask a lead to ${verb.value.toLowerCase()}`)

async function bringIn() {
  busy.value = true
  try {
    const r = await post<{ landed: number; missed: number }>(`/canvases/${props.canvasId}/source/bring-in`, {})
    toast(r.missed ? `Brought in ${r.landed} of ${r.landed + r.missed} changes: ${r.missed} touched lines written here too, so they're left for you.` : `Brought in the change ${place.value}`)
    showing.value = false
    void loadCanvas(props.canvasId, null, true)
  } catch (e) { toast(e instanceof Error ? e.message : 'Couldn\'t bring it in. Try again.') }
  finally { busy.value = false }
}
async function commit() {
  busy.value = true
  try {
    const r = await post<{ outcome: string; branch: string | null; commit: string | null; pullRequest: string | null; number: number | null }>(`/canvases/${props.canvasId}/source/commit`, {})
    toast(r.outcome === 'requested' ? `Asked a lead to ${verb.value.toLowerCase()} it: this project may not write there.`
      : r.outcome === 'saved' ? `Saved ${props.source.id} to ${props.source.serviceName ?? props.source.service}, as CoWork`
      : r.outcome === 'pull-request' ? `Committed ${r.commit?.slice(0, 7)} to ${r.branch} and opened pull request #${r.number} into ${props.source.branch}`
      : `Committed ${r.commit?.slice(0, 7)} to ${r.branch}`)
    void loadCanvas(props.canvasId, null, true)
  } catch (e) { toast(e instanceof Error ? e.message : 'Couldn\'t commit it. Try again.') }
  finally { busy.value = false }
}
</script>
<template>
  <!-- an issue's fields stay the service's: shown, never written here -->
  <div v-if="where === 'top' && !repo && (source.fields?.length || source.url)" class="mb-2 flex shrink-0 flex-wrap items-center gap-1.5 text-[12px] text-muted" data-testid="document-source-fields">
    <span v-for="f in source.fields ?? []" :key="f.label" class="rounded-full border border-border px-2 leading-[22px] whitespace-nowrap"><span class="opacity-75">{{ f.label }}</span> {{ f.value }}</span>
    <span class="max-sm:hidden">{{ source.readOnly ? 'Read only here: it’s written in its own service.' : 'Fields stay in ' + (source.serviceName ?? source.service) + '; the description is written here.' }}</span>
    <a v-if="source.url" :href="source.url" target="_blank" rel="noopener" class="ml-auto inline-flex items-center gap-1 text-accent-text" data-testid="document-source-open">Open in {{ source.serviceName ?? source.service }}<ExternalLink :size="11" /></a>
  </div>
  <div v-if="where === 'top' && outside" class="drift mb-2 shrink-0 rounded-[8px] border px-3 py-2 text-[12.5px]" role="status" data-testid="document-source-changed">
    <div class="flex flex-wrap items-center gap-x-2 gap-y-1">
      <b class="font-semibold text-idle-text">Changed {{ place }} at {{ at(outside.at) }}</b>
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
    <span v-if="repo" class="inline-flex items-center gap-1 whitespace-nowrap" data-testid="document-source-where"><GitBranch :size="12" />{{ source.branch }}</span>
    <span v-if="source.written" class="inline-flex items-center gap-1 whitespace-nowrap max-sm:hidden" data-testid="document-source-written">
      <GitCommitHorizontal :size="12" />{{ !repo ? 'saved' : source.written.pullRequest ? `pull request into ${source.branch}` : `committed ${source.written.commit?.slice(0, 7)}` }} at {{ at(source.written.at) }}</span>
    <span v-if="requester && !source.lead" class="text-idle-text" data-testid="document-source-requested">{{ requester }} asked a lead to commit it</span>
    <span v-if="source.readOnly" class="text-muted" data-testid="document-source-read-only">Read only here</span>
    <Button v-if="editable && !source.readOnly" size="sm" class="h-7 px-2.5 text-[12.5px]" :disabled="busy || !!outside" :title="outside ? `Bring in the change ${place} first` : undefined"
      data-testid="document-source-commit" @click="commit">{{ commitLabel }}</Button>
  </template>
</template>
<style scoped>
.drift { border-color: color-mix(in srgb, var(--idle) 45%, var(--border)); background: color-mix(in srgb, var(--idle) 8%, transparent); }
.del { color: var(--error-text); }
.add { color: var(--running-text); }
</style>
