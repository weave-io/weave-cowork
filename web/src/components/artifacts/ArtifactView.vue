<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { FileQuestion } from 'lucide-vue-next'
import type { Artifact, ArtifactVersion } from '@/artifacts'
import { FALLBACK_VIEWER, viewerFor, viewerOf } from '@/canvas/registry'
import { Spinner } from '@/components/ui/spinner'
import { EmptyState } from '@/components/ui/empty-state'

// One artifact version, shown by the viewer declared for its kind (@/canvas: a page in a sandboxed frame, a document rendered, an image, a
// table, a PDF in the browser's viewer, else the download). This fetches the text a viewer draws from, and says when a version was redacted,
// is loading or couldn't be loaded; the viewer draws the rest.
const props = defineProps<{ artifact: Artifact; version: ArtifactVersion }>()
const declared = computed(() => viewerOf(props.version.kind, props.artifact.viewer))
// a viewer that draws from the file's address shows the download when there's no address
const viewer = computed(() => declared.value.source === 'url' && !props.version.url ? viewerFor(FALLBACK_VIEWER) : declared.value)
const text = ref<string | null>(null), failed = ref(false), loading = ref(false)
const raw = computed(() => `/api/artifacts/${props.artifact.id}/versions/${props.version.version}/raw/${props.version.entry.split('/').map(encodeURIComponent).join('/')}`)
const needsText = computed(() => viewer.value.source === 'text' && !props.version.redacted)
watch(() => [raw.value, needsText.value] as const, async ([url, need]) => {
  text.value = null; failed.value = false
  if (!need) return
  loading.value = true
  try { const r = await fetch(url, { credentials: 'same-origin' }); if (!r.ok) throw new Error(); if (url === raw.value) text.value = await r.text() }
  catch { failed.value = true } finally { loading.value = false }
}, { immediate: true })
const waiting = computed(() => needsText.value && text.value == null)
</script>
<template>
  <div class="artifact-stage h-full min-h-0 overflow-auto" data-testid="artifact-view" :data-kind="version.kind" :data-version="version.version">
    <EmptyState v-if="version.redacted" :icon="FileQuestion" title="This version was redacted" description="Its files are gone. That it was shown stays in the thread and the audit." class="mt-10" />
    <div v-else-if="waiting && loading" class="grid h-40 place-items-center"><Spinner /></div>
    <EmptyState v-else-if="waiting && failed" :icon="FileQuestion" title="Couldn't load it" description="Try again in a moment." class="mt-10" />
    <component :is="(waiting ? viewerFor(FALLBACK_VIEWER) : viewer).component" v-else :artifact="artifact" :version="version" :text="text" />
  </div>
</template>
