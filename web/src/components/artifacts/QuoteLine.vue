<script setup lang="ts">
import { computed } from 'vue'
import { useRouter } from 'vue-router'
import { CornerDownRight, WandSparkles } from 'lucide-vue-next'
import type { Post } from '@/types'
import { canvas, openInCanvas } from '@/artifacts'
import { threadPath } from '@/threads'
import { dayOf, timeOf } from '@/canvas/history'
import { canvasData } from '@/canvases'
import { boards, partsOf, selectionWords } from '@/whiteboard/agents'
import { TURN_INTO } from '@/whiteboard/turnInto'

const quoteTime = (at: number, now: number) => { const d = dayOf(at, now); return d === 'Today' ? timeOf(at) : `${d === 'Yesterday' ? 'yesterday' : d} ${timeOf(at)}` }

// A reply written under the canvas quotes what its author was looking at (an artifact, or another canvas) and its version; clicking it shows
// that version.
const props = defineProps<{ post: Post }>()
const router = useRouter()
const q = computed(() => props.post.meta?.quote ?? {})
// a shared state (a document, a package's shared kind) quoted as it is now has no version (0): a document's versions are the ones someone
// named, and the quote opens it as it is
const now = computed(() => q.value.canvasId != null && !q.value.version)
// which version: an artifact's number; a canvas's named version, or when that version was made (its versions have no numbers, Canvas history);
// a quote from before either was recorded says the number
const which = computed(() => q.value.canvasId != null && q.value.named ? String(q.value.named)
  : q.value.canvasId != null && typeof q.value.at === 'number' ? `as of ${quoteTime(q.value.at, Date.now())}`
  : `v${q.value.version}`)
// a whiteboard quoted with the parts its author had selected (whiteboard slice 2): "3 selected: 2 stickies and Retry in 1 h"
const parts = computed<string[]>(() => Array.isArray(q.value.parts) ? q.value.parts : [])
const selectedWords = computed(() => parts.value.length ? selectionWords(parts.value, partsOf(Number(q.value.canvasId), canvasData(Number(q.value.canvasId))?.whiteboard?.parts)) : '')
// Turn into a Diagram or a Plan (whiteboard slice 4): the mention says what it asks; the quote says of what, and takes you to those parts
const turnInto = computed(() => TURN_INTO.find(t => t.kind === q.value.turnInto) ?? null)
function open() {
  const root = props.post.threadId
  if (root == null) return
  const kind = q.value.canvasId != null ? String(q.value.kind) : 'artifact'
  const id = Number(q.value.canvasId ?? q.value.artifactId)
  const version = now.value ? null : Number(q.value.version)
  if (turnInto.value && parts.value.length) boards.focus = { canvasId: id, part: parts.value[0], at: Date.now() }
  if (canvas.host === root) openInCanvas(root, id, version, kind)
  else router.push({ path: threadPath(props.post.channelId, root), query: { [kind === 'artifact' ? 'a' : 'canvas']: String(id), ...(version != null ? { v: String(version) } : {}) } })
}
</script>
<template>
  <button type="button" class="mt-0.5 mb-0.5 flex max-w-full cursor-pointer items-center gap-1 rounded-[6px] border-0 bg-transparent p-0 text-left text-[12.5px] text-muted hover:text-accent-text" data-testid="post-quote" @click="open">
    <template v-if="turnInto">
      <WandSparkles :size="13" class="shrink-0" aria-hidden="true" />
      <span class="min-w-0 truncate" data-testid="post-quote-turn-into">Turn into {{ turnInto.label.replace(/^A /, 'a ') }} · from <b class="font-semibold text-text">{{ selectedWords }}</b> on <b class="font-semibold text-text">{{ q.title }}</b></span>
    </template>
    <template v-else>
    <CornerDownRight :size="13" class="shrink-0" aria-hidden="true" />
    <span class="min-w-0 truncate">About <b class="font-semibold text-text">{{ q.title }}</b><template v-if="!now"> · {{ which }}</template><template v-if="parts.length"> · <span data-testid="post-quote-parts">{{ parts.length }} selected: {{ selectedWords }}</span></template></span>
    </template>
  </button>
</template>
