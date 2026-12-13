<script setup lang="ts">
import { computed } from 'vue'
import { Download, FileQuestion } from 'lucide-vue-next'
import type { Artifact, ArtifactVersion } from '@/artifacts'
import { Button } from '@/components/ui/button'
import { EmptyState } from '@/components/ui/empty-state'
// Anything no other viewer shows: it downloads.
const props = defineProps<{ artifact: Artifact; version: ArtifactVersion; text: string | null }>()
const download = computed(() => `/api/artifacts/${props.artifact.id}/versions/${props.version.version}/download`)
</script>
<template>
  <EmptyState :icon="FileQuestion" title="This kind of file can't be shown here" :description="`${version.entry} · download it to open it.`" class="mt-10">
    <template #action><Button as="a" :href="download" variant="outline" size="sm" class="mt-3 gap-1.5"><Download :size="14" />Download</Button></template>
  </EmptyState>
</template>
