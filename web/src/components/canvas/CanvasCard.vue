<script setup lang="ts">
import { computed } from 'vue'
import { useRouter } from 'vue-router'
import { FileDiff, FileText, Globe, ListChecks, PanelsTopLeft, Presentation } from 'lucide-vue-next'
import { othersOn } from '@/presence'
import { memberById, store } from '@/store'
import MemberAvatar from '../MemberAvatar.vue'
import { findCanvasKind } from '@/canvas'
import type { Post } from '@/types'
import { canvas, isActive, openInCanvas } from '@/artifacts'
import { threadPath } from '@/threads'
import { Button } from '@/components/ui/button'
import { KindChip } from '@/components/ui/kind-chip'

// A canvas's card in the thread (mockups/cowork/canvas-kinds.html): its kind's icon, its title, its kind and when it was last changed (no
// version number: a canvas changes with every edit, and its versions are picked by time, mockups/cowork/canvas-versions.html), and Open. Conversation's
// thread view builds it from CanvasOpened and keeps its version in step. In the full view, Open shows it in the canvas beside the thread; from
// the quick look it opens the full view with the canvas.
const props = defineProps<{ post: Post }>()
const router = useRouter()
const m = computed(() => props.post.meta ?? {})
const id = computed(() => Number(m.value.canvasId))
const kind = computed(() => String(m.value.kind ?? 'canvas'))
const icon = computed(() => kind.value === 'plan' ? ListChecks : kind.value === 'changes' ? FileDiff : kind.value === 'preview' ? Globe : kind.value === 'document' ? FileText : kind.value === 'whiteboard' ? Presentation : PanelsTopLeft)
// who's in it now (presence), as on the canvas's tab
const here = computed(() => props.post.threadId == null ? [] : othersOn(props.post.threadId, `${kind.value}:${id.value}`, store.meId).flatMap(e => { const x = memberById(e.memberId); return x ? [x] : [] }))
// a document's versions are the ones someone named: "v2 · Ready for review", or that it's being written
const named = computed(() => m.value.named != null ? `v${m.value.named} · ${m.value.name}` : null)
// a live kind (Changes, Preview) has no versions: it says live in their place
const live = computed(() => findCanvasKind(kind.value)?.live === true)
const on = computed(() => canvas.threadId === props.post.threadId && isActive(kind.value, id.value))
const when = computed(() => m.value.at ? new Date(m.value.at).toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' }) : '')

function open() {
  const root = props.post.threadId!
  if (canvas.host === root) openInCanvas(root, id.value, null, kind.value)
  else router.push({ path: threadPath(props.post.channelId, root), query: { canvas: String(id.value) } })
}
</script>
<template>
  <div class="my-1.5 ml-[54px] grid max-w-[560px] cursor-pointer grid-cols-[60px_minmax(0,1fr)_auto] items-center gap-3 rounded-card border bg-card-bg px-2.5 py-2 transition-colors"
    :class="on ? 'border-accent shadow-[0_0_0_1px_var(--accent)]' : 'border-border hover:border-[color-mix(in_srgb,var(--accent)_55%,var(--border))]'"
    role="button" tabindex="0" :aria-label="`Open ${post.body}`" data-testid="canvas-card" :data-kind="kind" :data-canvas="id" :data-version="m.version"
    @click="open" @keydown.enter.prevent="open" @keydown.space.prevent="open">
    <div class="grid h-[42px] w-[60px] place-items-center rounded-[6px] border border-border bg-[color-mix(in_srgb,var(--text)_6%,var(--card-bg))] text-muted" aria-hidden="true">
      <component :is="icon" :size="18" />
    </div>
    <div class="min-w-0">
      <b class="block truncate text-[13.5px] font-semibold" data-testid="canvas-card-title">{{ post.body }}</b>
      <div class="mt-0.5 flex flex-wrap items-center gap-1.5 text-[12px] text-muted">
        <KindChip :label="kind" />
        <span v-if="kind === 'document'" data-testid="canvas-card-meta">{{ named ?? 'written together' }}<template v-if="m.status === 'closed'"> · closed</template><template v-else-if="when"> · {{ named ? 'named' : 'opened' }} {{ when }}</template></span>
        <span v-else-if="kind === 'whiteboard'" data-testid="canvas-card-meta">drawn together<template v-if="m.status === 'closed'"> · closed</template><template v-else-if="when"> · opened {{ when }}</template></span>
        <span v-else data-testid="canvas-card-meta">{{ kind }}<template v-if="live"> · live</template><template v-if="m.status === 'closed'"> · closed</template><template v-else-if="when"> · {{ !live && (m.version ?? 1) > 1 ? 'updated' : 'opened' }} {{ when }}</template></span>
        <span v-if="here.length" class="flex items-center gap-1" data-testid="canvas-card-here"><span class="flex -space-x-1"><MemberAvatar v-for="x in here.slice(0, 4)" :key="x.id" :member="x" size="xs" class="ring-2 ring-card-bg" /></span>{{ here.length }} here</span>
      </div>
    </div>
    <Button variant="outline" size="sm" class="h-7 px-2.5 text-[12.5px]" tabindex="-1" data-testid="canvas-card-open" @click.stop="open">Open</Button>
  </div>
</template>
