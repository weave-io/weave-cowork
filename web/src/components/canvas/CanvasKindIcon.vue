<script setup lang="ts">
import type { Component } from 'vue'
import { Shapes } from 'lucide-vue-next'
// A canvas kind's icon: a package's own SVG (a data address from its canvas.json's "icon"), drawn as a mask so it takes the text colour in either
// theme, or a built-in kind's icon component, or a generic one.
defineProps<{ icon?: string | null; fallback?: Component; size?: number }>()
</script>
<template>
  <span v-if="icon" class="inline-block shrink-0 bg-current" aria-hidden="true" data-testid="canvas-kind-icon"
    :style="{ width: `${size ?? 16}px`, height: `${size ?? 16}px`, maskImage: `url(&quot;${icon}&quot;)`, WebkitMaskImage: `url(&quot;${icon}&quot;)`, maskSize: 'contain', WebkitMaskSize: 'contain', maskRepeat: 'no-repeat', WebkitMaskRepeat: 'no-repeat', maskPosition: 'center' }" />
  <component :is="fallback ?? Shapes" v-else :size="size ?? 16" aria-hidden="true" />
</template>
