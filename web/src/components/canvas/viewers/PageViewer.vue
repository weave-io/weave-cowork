<script setup lang="ts">
import type { Artifact, ArtifactVersion } from '@/artifacts'
import { withScheme } from '@/artifacts'
import { scheme } from '@/theme'
// A page (and anything it loads) runs in a frame with sandbox="allow-scripts" and no allow-same-origin, from a short-lived signed address
// served with a CSP sandbox and connect-src 'none': an opaque origin, no cookies, no CoWork API, nowhere else to reach. It follows the app's
// light or dark through its address's #scheme=.
defineProps<{ artifact: Artifact; version: ArtifactVersion; text: string | null }>()
</script>
<template>
  <iframe :key="version.url!" :src="withScheme(version.url!, scheme)" sandbox="allow-scripts" referrerpolicy="no-referrer" :title="version.title"
    class="block h-full min-h-[440px] w-full rounded-[8px] border-0 bg-white shadow-[0_1px_3px_rgba(0,0,0,.2)]" data-testid="artifact-frame" />
</template>
