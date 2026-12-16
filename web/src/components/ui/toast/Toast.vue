<script setup lang="ts">
import { toastAction, toastText, runToastAction } from '../../../toast'
</script>
<template>
  <div v-if="toastText" role="status" aria-live="polite" data-testid="toast"
    class="pointer-events-none fixed bottom-20 left-1/2 z-50 flex max-w-[calc(100%-24px)] -translate-x-1/2 items-center gap-2.5 rounded-full border border-border-strong bg-card-bg px-3.5 py-1.5 text-[13px] text-text shadow-(--menu-shadow)">
    <span class="truncate">{{ toastText }}</span>
    <button v-if="toastAction" type="button" class="pointer-events-auto shrink-0 cursor-pointer border-0 bg-transparent p-0 text-[13px] font-medium text-accent-text hover:underline" data-testid="toast-action" @click="runToastAction">{{ toastAction.label }}</button>
  </div>
</template>
