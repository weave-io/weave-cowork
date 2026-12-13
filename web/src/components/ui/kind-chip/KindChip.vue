<script setup lang="ts">
import { viewerFor } from '@/canvas'
// What a canvas is, as a small chip (HTML, MD, CSV …): on an artifact's card, its canvas tab and its own page. `kind` is an artifact's kind
// (its viewer's chip); `label` is the chip itself, for other canvas kinds.
defineProps<{ kind?: string; label?: string }>()
</script>
<template><span class="kind-chip" data-testid="kind-chip">{{ label ?? viewerFor(kind).chip }}</span></template>
