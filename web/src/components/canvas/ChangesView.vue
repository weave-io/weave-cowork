<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { GitBranch, File as FileIcon } from 'lucide-vue-next'
import { Spinner } from '@/components/ui/spinner'
import { RelativeTime } from '@/components/ui/relative-time'
import { diffLines, workspaceCanvases } from '@/workspace-canvases'

// The Changes canvas's body (mockups/cowork/canvas-kinds.html, step 3): the branch against its base with the totals, the changed files with
// their +/− counts (pick one), and the picked file's unified diff with old and new line numbers. It's live: what the server last heard from the
// agent's runner, asked again when the agent works in the thread. While the runner is away it says who it's waiting for, over the last
// changes it had, dimmed.
const props = defineProps<{ canvasId: number; agent: string }>()
const entry = computed(() => workspaceCanvases.changes[props.canvasId])
const answer = computed(() => entry.value?.data ?? null)
const changes = computed(() => answer.value?.changes ?? null)
const picked = ref<string | null>(null)
// the file shown: the one picked while it's still changed, else the first
const file = computed(() => changes.value?.files.find(f => f.path === picked.value) ?? changes.value?.files[0] ?? null)
watch(file, f => { if (f) picked.value = f.path })
const lines = computed(() => file.value?.patch ? diffLines(file.value.patch) : [])
const count = computed(() => (changes.value?.files.length ?? 0) + (changes.value?.moreFiles ?? 0))
const at = computed(() => answer.value?.at ? new Date(answer.value.at).toISOString() : null)
</script>
<template>
  <div class="changes relative h-full min-h-0 overflow-auto rounded-card border border-border bg-card-bg" data-testid="changes" :data-files="changes?.files.length ?? 0">
    <div v-if="answer?.waitingFor" class="sticky top-0 z-[1] border-b border-idle/45 bg-idle/10 px-3 py-2.5 text-[13px]" role="status" data-testid="changes-waiting">
      <b class="flex items-center gap-2 font-semibold text-idle-text"><span class="size-2 shrink-0 rounded-full border-[1.5px] border-idle" />Waiting for {{ answer.waitingFor }}</b>
      <p class="m-0 mt-1 text-[12.5px] text-muted">{{ changes ? 'These are the changes as they were' : 'The changes show once it\'s back' }}<template v-if="changes && at">, <RelativeTime :at="at" /></template>.</p>
    </div>
    <div v-if="!entry" class="grid h-full place-items-center p-6"><Spinner /></div>
    <p v-else-if="!changes" class="m-0 p-4 text-[13px] text-muted" data-testid="changes-problem">{{ answer?.problem ?? (entry.failed ? 'Couldn\'t ask for the changes. Try again.' : '') }}</p>
    <div v-else :class="answer?.waitingFor && 'opacity-60'">
      <div class="flex flex-wrap items-center gap-1.5 border-b border-border px-3 py-2 text-[12.5px] text-muted" data-testid="changes-summary">
        <GitBranch :size="13" aria-hidden="true" />
        <span v-if="changes.branch" class="font-mono text-text">{{ changes.branch }}</span><span v-else>The workspace</span>
        against <span class="font-mono">{{ changes.base }}</span>
        <template v-if="count"> · {{ count }} {{ count === 1 ? 'file' : 'files' }} <span class="add">+{{ changes.added }}</span> <span class="del">−{{ changes.removed }}</span></template>
      </div>
      <p v-if="!count" class="m-0 p-4 text-[13px] text-muted" data-testid="changes-none">No changes yet: the branch is where {{ changes.base }} was.</p>
      <template v-else>
        <ul class="m-0 list-none border-b border-border p-1" data-testid="changes-files">
          <li v-for="f in changes.files" :key="f.path" tabindex="0" role="button" :aria-pressed="f.path === file?.path" data-testid="changes-file" :data-path="f.path"
            class="flex cursor-pointer items-center gap-2 rounded-[6px] px-2 py-[5px] font-mono text-[12px] hover:bg-text/5" :class="f.path === file?.path && 'bg-text/8'"
            @click="picked = f.path" @keydown.enter="picked = f.path">
            <FileIcon :size="12" class="shrink-0 text-muted" aria-hidden="true" />
            <span class="min-w-0 flex-1 truncate" :title="f.oldPath ? `${f.oldPath} → ${f.path}` : f.path">{{ f.path }}</span>
            <span v-if="f.status !== 'modified'" class="font-sans text-[11px] text-muted">{{ f.status === 'added' ? 'new' : f.status }}</span>
            <template v-if="f.binary"><span class="font-sans text-[11px] text-muted">binary</span></template>
            <template v-else><span v-if="f.added || !f.removed" class="add">+{{ f.added }}</span><span v-if="f.removed" class="del">−{{ f.removed }}</span></template>
          </li>
          <li v-if="changes.moreFiles" class="px-2 py-[5px] text-[12px] text-muted">and {{ changes.moreFiles }} more {{ changes.moreFiles === 1 ? 'file' : 'files' }}</li>
        </ul>
        <div v-if="file" class="diff overflow-x-auto font-mono text-[12px] leading-5" data-testid="changes-diff" :data-path="file.path">
          <p v-if="file.binary" class="m-0 px-3 py-2 font-sans text-muted">A binary file: no lines to show.</p>
          <p v-else-if="!file.patch" class="m-0 px-3 py-2 font-sans text-muted">{{ file.status === 'renamed' ? 'Renamed, with no lines changed.' : 'Too much changed to show here: there\'s more than the canvas shows at once.' }}</p>
          <template v-else>
            <div v-for="(l, i) in lines" :key="i" class="ln" :class="l.kind" :data-kind="l.kind">
              <template v-if="l.kind === 'hunk' || l.kind === 'note'">{{ l.text }}</template>
              <template v-else><span>{{ l.old ?? '' }}</span><span>{{ l.new ?? '' }}</span><span>{{ l.kind === 'add' ? '+' : l.kind === 'del' ? '−' : ' ' }}</span><span>{{ l.text }}</span></template>
            </div>
            <p v-if="file.patchCut" class="m-0 px-3 py-2 font-sans text-[12px] text-muted">… the rest of this file's changes are too long to show here.</p>
          </template>
        </div>
      </template>
    </div>
  </div>
</template>
<style scoped>
.add { color: var(--diff-add-text); }
.del { color: var(--diff-del-text); }
.ln { display: grid; grid-template-columns: 38px 38px 16px max-content; white-space: pre; min-width: 100%; }
.ln > span:nth-child(-n+2) { color: var(--muted); text-align: right; padding-right: 8px; opacity: .7; user-select: none; }
.ln.add { background: color-mix(in srgb, var(--diff-add) 13%, transparent); }
.ln.del { background: color-mix(in srgb, var(--diff-del) 13%, transparent); }
.ln.add > span:nth-child(3) { color: var(--diff-add-text); }
.ln.del > span:nth-child(3) { color: var(--diff-del-text); }
.ln.hunk { display: block; color: var(--muted); background: color-mix(in srgb, var(--accent) 8%, transparent); padding-left: 10px; }
.ln.note { display: block; color: var(--muted); padding-left: 10px; font-style: italic; }
</style>
