<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { Globe, RotateCw } from 'lucide-vue-next'
import { Button } from '@/components/ui/button'
import { Spinner } from '@/components/ui/spinner'
import { loadPreview, workspaceCanvases } from '@/workspace-canvases'

// The Preview canvas's body (mockups/cowork/canvas-kinds.html, step 3): an address bar (reload; localhost:5173 · from researcher's workspace)
// over the dev server's page in a frame. The page is on a host of its own, signed for this person for 30 minutes, so it's apart from CoWork:
// it gets its own scripts, storage and WebSockets (hot reload), and never CoWork's cookie. The frame keeps its address while the page runs;
// a reload, or an address about to run out, takes the newest one. While the runner is away it says who it's waiting for.
const props = defineProps<{ canvasId: number; agent: string; closed?: boolean }>()
const entry = computed(() => workspaceCanvases.previews[props.canvasId])
const answer = computed(() => entry.value?.data ?? null)
const src = ref<string | null>(null), srcExpires = ref(0), frameKey = ref(0), reloading = ref(false)

function take() { if (answer.value?.address) { src.value = answer.value.address; srcExpires.value = answer.value.expires ?? 0; frameKey.value++ } }
watch(answer, a => {
  if (!a?.address) return
  // the first address, or a fresh one when the frame's is about to run out (its page would stop reaching the dev server)
  if (!src.value || srcExpires.value - Date.now() / 1000 < 120) take()
}, { immediate: true })

async function reload() {
  reloading.value = true
  try { await loadPreview(props.canvasId); take() } finally { reloading.value = false }
}
const where = computed(() => answer.value ? `localhost:${answer.value.port}${answer.value.path === '/' ? '' : answer.value.path}` : '')
const showing = computed(() => !!src.value && !answer.value?.waitingFor && !answer.value?.problem && !props.closed)
</script>
<template>
  <div class="relative flex h-full min-h-[380px] flex-col overflow-hidden rounded-card border border-border bg-card-bg" data-testid="preview" :data-status="answer?.status ?? ''">
    <div class="flex shrink-0 items-center gap-1.5 border-b border-border px-2 py-1.5">
      <Button variant="toolbar-icon" size="toolbar" aria-label="Reload" title="Reload" data-testid="preview-reload" :disabled="reloading" @click="reload"><RotateCw :size="15" /></Button>
      <span class="flex h-7 min-w-0 flex-1 items-center gap-1.5 overflow-hidden rounded-full border border-border bg-main-bg px-2.5 text-[12.5px] whitespace-nowrap" data-testid="preview-address">
        <Globe :size="13" class="shrink-0 text-muted" aria-hidden="true" />
        <span class="font-mono text-text">{{ where || '…' }}</span>
        <span class="truncate text-muted">· from {{ agent }}'s workspace</span>
      </span>
    </div>
    <div v-if="answer?.waitingFor" class="border-b border-idle/45 bg-idle/10 px-3 py-2.5 text-[13px]" role="status" data-testid="preview-waiting">
      <b class="flex items-center gap-2 font-semibold text-idle-text"><span class="size-2 shrink-0 rounded-full border-[1.5px] border-idle" />Waiting for {{ answer.waitingFor }}</b>
      <p class="m-0 mt-1 text-[12.5px] text-muted">The preview shows again once it's back.</p>
    </div>
    <div v-if="!entry" class="grid flex-1 place-items-center"><Spinner /></div>
    <p v-else-if="closed" class="m-0 p-4 text-[13px] text-muted">This preview was closed.</p>
    <p v-else-if="answer?.problem" class="m-0 p-4 text-[13px] text-muted" data-testid="preview-problem">{{ answer.problem }}</p>
    <p v-else-if="entry.failed && !answer" class="m-0 p-4 text-[13px] text-muted">Couldn't ask for the preview. Try again.</p>
    <iframe v-if="showing" :key="frameKey" :src="src!" class="min-h-0 w-full flex-1 border-0 bg-white" :title="`Preview of ${where}`" data-testid="preview-frame"
      sandbox="allow-scripts allow-same-origin allow-forms allow-popups allow-modals" referrerpolicy="no-referrer" allow="clipboard-write" />
  </div>
</template>
