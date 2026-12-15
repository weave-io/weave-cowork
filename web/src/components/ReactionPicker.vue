<script setup lang="ts">
import { ref } from 'vue'
import { DropdownMenu, DropdownMenuContent, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import { FREQUENT, SIGNALS } from '../reactions'
import { store } from '../store'

// The emoji to react with (everyday conversation, slice 1): a grid of the frequent ones. Its trigger is the slot (the add button under a post,
// or the smile in the post's hover tools).
// on an agent's answer in a thread, the signals it acts on come first, each saying what it does
defineProps<{ signals?: boolean }>()
const emit = defineEmits<{ pick: [emoji: string] }>()
const open = ref(false)
// picking closes it, so the next key goes back to where it was (the composer), not to another emoji
function pick(e: string) { open.value = false; emit('pick', e) }
</script>
<template>
  <DropdownMenu v-model:open="open">
    <DropdownMenuTrigger as-child><slot /></DropdownMenuTrigger>
    <DropdownMenuContent align="start" class="w-[284px] p-1.5" data-testid="reaction-picker">
      <template v-if="signals">
        <div class="px-1 pb-1 text-[12px] text-muted">Signals the agent acts on</div>
        <button v-for="s in SIGNALS" :key="s.emoji" type="button" :data-emoji="s.emoji" data-testid="reaction-signal"
          class="flex w-full cursor-pointer items-start gap-2 rounded-[6px] border-0 bg-transparent px-1.5 py-1 text-left text-[12.5px] text-muted hover:bg-text/7 focus-visible:bg-text/7"
          @click="pick(s.emoji)"><span class="w-5 shrink-0 text-center text-[15px]">{{ s.emoji }}</span><span><b class="font-medium text-text">{{ s.name }}</b> · {{ s.does }}</span></button>
        <div class="my-1 border-t border-border" />
      </template>
      <div class="px-1 pb-1 text-[12px] text-muted">React</div>
      <div class="grid grid-cols-8 gap-0.5">
        <button v-for="e in FREQUENT" :key="e" type="button" :aria-label="`React ${e}`" :data-emoji="e"
          class="grid h-8 w-8 cursor-pointer place-items-center rounded-[6px] border-0 bg-transparent text-[17px] hover:bg-text/7 focus-visible:bg-text/7"
          @click="pick(e)">{{ e }}</button>
      </div>
      <template v-if="store.customEmoji.length">
        <div class="px-1 pt-1.5 pb-1 text-[12px] text-muted">{{ store.serverName }}</div>
        <div class="grid grid-cols-8 gap-0.5">
          <button v-for="n in store.customEmoji" :key="n" type="button" :aria-label="`React :${n}:`" :title="`:${n}:`" :data-emoji="`:${n}:`"
            class="grid h-8 w-8 cursor-pointer place-items-center rounded-[6px] border-0 bg-transparent hover:bg-text/7 focus-visible:bg-text/7" @click="pick(`:${n}:`)"><img :src="`/api/emoji/${n}`" :alt="`:${n}:`" class="size-[18px] object-contain" /></button>
        </div>
      </template>
    </DropdownMenuContent>
  </DropdownMenu>
</template>
