<script setup lang="ts">
import type { Artifact, ArtifactVersion } from '@/artifacts'
// A PDF in the browser's own viewer, from its signed address.
defineProps<{ artifact: Artifact; version: ArtifactVersion; text: string | null }>()
</script>
<template>
  <iframe :key="version.url!" :src="version.url!" referrerpolicy="no-referrer" :title="version.title"
    class="block h-full min-h-[440px] w-full rounded-[8px] border-0 bg-white" data-testid="artifact-frame" />
</template>
