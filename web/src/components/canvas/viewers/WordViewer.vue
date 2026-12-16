<script setup lang="ts">
import { ref, watch } from 'vue'
import DOMPurify from 'dompurify'
import { FileText } from 'lucide-vue-next'
import type { Artifact, ArtifactVersion } from '@/artifacts'
import { Spinner } from '@/components/ui/spinner'

// A Word file (.docx), read only (writing together, decision 7): its text and headings, lists, tables and emphasis drawn as a document, made
// from the file in the browser (mammoth), cleaned like any rendered post. It's changed in Word: Download gives the file.
const props = defineProps<{ artifact: Artifact; version: ArtifactVersion; text: string | null }>()
const html = ref<string | null>(null), failed = ref(false)

watch(() => props.version.url, async url => {
  html.value = null; failed.value = false
  if (!url) return
  try {
    const r = await fetch(url, { credentials: 'same-origin' })
    if (!r.ok) throw new Error(String(r.status))
    const { default: mammoth } = await import('mammoth/mammoth.browser')
    const out = await mammoth.convertToHtml({ arrayBuffer: await r.arrayBuffer() })
    if (url === props.version.url) html.value = DOMPurify.sanitize(out.value, { FORBID_TAGS: ['style'], FORBID_ATTR: ['style'] })
  } catch { failed.value = true }
}, { immediate: true })
</script>
<template>
  <div class="grid gap-2" data-testid="artifact-word">
    <div class="flex items-center gap-2 rounded-[8px] bg-accent-dim px-2.5 py-1.5 text-[12.5px]"><FileText :size="14" class="shrink-0" />A Word file, read only here. Download it to change it in Word.</div>
    <p v-if="failed" class="text-[13px] text-error-text">Couldn't read this Word file. Download it instead.</p>
    <div v-else-if="html === null" class="grid h-40 place-items-center"><Spinner /></div>
    <article v-else class="doc mx-auto w-full max-w-[760px] rounded-[8px] bg-card-bg px-7 py-6 shadow-[0_1px_3px_rgba(0,0,0,.2)]" data-testid="artifact-word-doc" v-html="html" />
  </div>
</template>
