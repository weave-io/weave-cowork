<script setup lang="ts">
import { computed } from 'vue'
import { useRouter } from 'vue-router'
import { CornerDownRight } from 'lucide-vue-next'
import type { Post } from '@/types'
import { canvas, openInCanvas } from '@/artifacts'
import { threadPath } from '@/threads'

// A reply written under the canvas quotes what its author was looking at (an artifact, or another canvas) and its version; clicking it shows
// that version.
const props = defineProps<{ post: Post }>()
const router = useRouter()
const q = computed(() => props.post.meta?.quote ?? {})
// a shared state (a document, a package's shared kind) quoted as it is now has no version (0): a document's versions are the ones someone
// named, and the quote opens it as it is
const now = computed(() => q.value.canvasId != null && !q.value.version)
function open() {
  const root = props.post.threadId
  if (root == null) return
  const kind = q.value.canvasId != null ? String(q.value.kind) : 'artifact'
  const id = Number(q.value.canvasId ?? q.value.artifactId)
  const version = now.value ? null : Number(q.value.version)
  if (canvas.host === root) openInCanvas(root, id, version, kind)
  else router.push({ path: threadPath(props.post.channelId, root), query: { [kind === 'artifact' ? 'a' : 'canvas']: String(id), ...(version != null ? { v: String(version) } : {}) } })
}
</script>
<template>
  <button type="button" class="mt-0.5 mb-0.5 flex max-w-full cursor-pointer items-center gap-1 rounded-[6px] border-0 bg-transparent p-0 text-left text-[12.5px] text-muted hover:text-accent-text" data-testid="post-quote" @click="open">
    <CornerDownRight :size="13" class="shrink-0" aria-hidden="true" />
    <span class="min-w-0 truncate">About <b class="font-semibold text-text">{{ q.title }}</b><template v-if="!now"> · v{{ q.version }}</template></span>
  </button>
</template>
