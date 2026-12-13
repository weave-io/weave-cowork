<script setup lang="ts">
import type { Artifact, ArtifactVersion } from '@/artifacts'
// An image or an SVG, as an image (an SVG's scripts don't run in an <img>).
defineProps<{ artifact: Artifact; version: ArtifactVersion; text: string | null }>()
</script>
<template>
  <div class="grid min-h-full place-items-center">
    <img :src="version.url!" :alt="version.title" referrerpolicy="no-referrer" class="max-h-full max-w-full rounded-[6px] bg-white shadow-[0_1px_3px_rgba(0,0,0,.2)]" data-testid="artifact-image" />
  </div>
</template>
