<script setup lang="ts">
import { computed } from 'vue'
// One emoji as text, or one of the server's own (":shipit:") as its small image (everyday conversation, slice 12).
const props = defineProps<{ emoji: string; size?: number }>()
const custom = computed(() => /^:([a-z0-9][a-z0-9_-]{1,31}):$/.exec(props.emoji)?.[1] ?? null)
</script>
<template>
  <img v-if="custom" :src="`/api/emoji/${custom}`" :alt="emoji" :title="emoji" class="inline-block object-contain align-[-3px]" :style="{ width: (size ?? 16) + 'px', height: (size ?? 16) + 'px' }" />
  <span v-else>{{ emoji }}</span>
</template>
