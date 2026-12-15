<script setup lang="ts">
import { toastText } from '../../../toast'
</script>
<template>
  <div v-if="toastText" role="status" aria-live="polite" data-testid="toast"
    class="pointer-events-none fixed bottom-20 left-1/2 z-50 max-w-[calc(100%-24px)] -translate-x-1/2 truncate rounded-full border border-border-strong bg-card-bg px-3.5 py-1.5 text-[13px] text-text shadow-(--menu-shadow)">{{ toastText }}</div>
</template>
