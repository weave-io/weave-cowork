<script setup lang="ts">
import { computed, inject, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import type { Artifact, ArtifactVersion } from '@/artifacts'
import { memberById, store } from '@/store'
import { resolved } from '@/theme'
import { CANVAS_HOST, encodeTheme, frameTheme } from '../bridge'

// An artifact drawn by a canvas package that's the viewer for its file type (its canvas.json's fileTypes; the server names it in the artifact's
// `viewer`, when the package is on in the artifact's project). The package's page runs in the same sandboxed frame as its kind, and this is the
// host's end of the canvas SDK for it: connect hands it the file it shows ({ id, title, path, version, text }) — the package says it reads
// artifacts — and nothing else; it can't write. Another version is a new page. Only this frame's own messages are answered.
const props = defineProps<{ artifact: Artifact; version: ArtifactVersion; text: string | null }>()
const host = inject(CANVAS_HOST, null)
const frame = ref<HTMLIFrameElement | null>(null)
const src = computed(() => props.artifact.viewer?.frame ? `${props.artifact.viewer.frame}#theme=${encodeTheme(frameTheme())}` : null)
const me = computed(() => { const m = store.meId != null ? memberById(store.meId) : null; return m ? { id: m.id, handle: m.handle, name: m.displayName } : null })

function post(msg: Record<string, unknown>) { frame.value?.contentWindow?.postMessage(JSON.parse(JSON.stringify({ cowork: 'canvas', v: 1, ...msg })), '*') }
function onMessage(e: MessageEvent) {
  if (!frame.value || e.source !== frame.value.contentWindow) return
  const m = e.data
  if (!m || typeof m !== 'object' || m.cowork !== 'canvas' || m.v !== 1) return
  const v = props.version
  switch (m.type) {
    case 'connect':
      return post({ type: 'result', id: m.id, ok: true, value: {
        input: null, state: null, version: v.version, me: me.value, theme: frameTheme(), can: { write: false }, canvas: null,
        artifact: { id: props.artifact.id, title: v.title, path: props.artifact.path, version: v.version, text: props.text ?? '' },
      } })
    case 'write': return post({ type: 'result', id: m.id, ok: false, error: 'A file shown in a thread changes only when the agent shows it again.' })
    case 'reply': if (typeof m.text === 'string' && m.text.trim()) host?.reply(m.text.slice(0, 4000)); return
    case 'attention': host?.attention(m.label == null ? null : String(m.label).slice(0, 80)); return
  }
}
onMounted(() => window.addEventListener('message', onMessage))
onBeforeUnmount(() => window.removeEventListener('message', onMessage))
watch(resolved, () => post({ type: 'theme', theme: frameTheme() }), { flush: 'post' })
</script>
<template>
  <div class="flex h-full min-h-[440px] flex-col" data-testid="package-viewer" :data-package="artifact.viewer?.kind">
    <iframe v-if="src" :key="`${version.version}`" ref="frame" :src="src" sandbox="allow-scripts" referrerpolicy="no-referrer" :title="version.title"
      class="block min-h-0 w-full flex-1 rounded-card border border-border bg-card-bg" data-testid="package-viewer-frame" />
  </div>
</template>
