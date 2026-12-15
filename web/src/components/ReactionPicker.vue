<script setup lang="ts">
import { ref } from 'vue'
import { DropdownMenu, DropdownMenuContent, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import { FREQUENT } from '../reactions'

// The emoji to react with (everyday conversation, slice 1): a grid of the frequent ones. Its trigger is the slot (the add button under a post,
// or the smile in the post's hover tools).
const emit = defineEmits<{ pick: [emoji: string] }>()
const open = ref(false)
// picking closes it, so the next key goes back to where it was (the composer), not to another emoji
function pick(e: string) { open.value = false; emit('pick', e) }
</script>
<template>
  <DropdownMenu v-model:open="open">
    <DropdownMenuTrigger as-child><slot /></DropdownMenuTrigger>
    <DropdownMenuContent align="start" class="w-[284px] p-1.5" data-testid="reaction-picker">
      <div class="px-1 pb-1 text-[12px] text-muted">React</div>
      <div class="grid grid-cols-8 gap-0.5">
        <button v-for="e in FREQUENT" :key="e" type="button" :aria-label="`React ${e}`" :data-emoji="e"
          class="grid h-8 w-8 cursor-pointer place-items-center rounded-[6px] border-0 bg-transparent text-[17px] hover:bg-text/7 focus-visible:bg-text/7"
          @click="pick(e)">{{ e }}</button>
      </div>
    </DropdownMenuContent>
  </DropdownMenu>
</template>
