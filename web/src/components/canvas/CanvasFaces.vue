<script setup lang="ts">
import { computed } from 'vue'
import { Eye } from 'lucide-vue-next'
import { memberById, store } from '@/store'
import { avatarColor } from '@/avatarColors'
import { faces, followingIn } from '@/presence'
import { Tooltip, TooltipContent, TooltipTrigger } from '@/components/ui/tooltip'
import MemberAvatar from '../MemberAvatar.vue'

// Who's in this thread's canvases, in the canvas header (writing together, slice 1): people are circles, agents rounded squares, each ringed in
// their own colour; whoever is on this tab first, the others dimmed. Click a face to follow them (their tab and where they are in it), again
// to stop; the face you follow has an eye on it.
const props = defineProps<{ threadId: number; tab: string | null; where: (tab: string, label?: string) => string }>()
const emit = defineEmits<{ follow: [memberId: number] }>()
const shown = computed(() => faces(props.threadId, props.tab, store.meId).flatMap(f => { const m = memberById(f.entry.memberId); return m ? [{ ...f, m }] : [] }))
const on = computed(() => followingIn(props.threadId))
</script>
<template>
  <div v-if="shown.length" class="flex items-center gap-[7px] pr-1" aria-label="Who's here" data-testid="canvas-faces">
    <Tooltip v-for="f in shown" :key="f.m.id">
      <TooltipTrigger as-child>
        <button type="button" class="face relative cursor-pointer border-0 bg-transparent p-0 transition-[transform,opacity] duration-150 hover:z-[2] hover:-translate-y-0.5"
          :class="[f.m.kind === 'agent' ? 'rounded-[8px]' : 'rounded-full', f.away && on !== f.m.id && 'opacity-45', on === f.m.id && 'on']"
          :style="{ '--c': avatarColor(f.m.id) }" :aria-label="on === f.m.id ? `Stop following ${f.m.displayName}` : `Follow ${f.m.displayName}`"
          :aria-pressed="on === f.m.id" data-testid="canvas-face" :data-member="f.m.id" :data-away="f.away || undefined" @click="emit('follow', f.m.id)">
          <MemberAvatar :member="f.m" size="sm" class="ring" />
          <span v-if="on === f.m.id" class="eye absolute -right-1 -bottom-1 grid size-3.5 place-items-center rounded-full text-white" aria-hidden="true"><Eye :size="9" :stroke-width="2.6" /></span>
        </button>
      </TooltipTrigger>
      <TooltipContent side="bottom" class="max-w-[260px]">
        <b class="font-semibold">{{ f.m.displayName }}</b><template v-if="f.m.kind === 'agent'"> · agent</template>
        <small class="block text-[12px] opacity-80">{{ where(f.entry.tab, f.entry.position?.label) }}</small>
        <small class="block text-[12px] opacity-80">{{ on === f.m.id ? 'Click to stop following' : f.away ? 'Click to follow (opens that canvas)' : 'Click to follow' }}</small>
      </TooltipContent>
    </Tooltip>
  </div>
</template>
<style scoped>
.face .ring { box-shadow: 0 0 0 2px var(--panel-bg), 0 0 0 3.5px var(--c); }
.face.on .ring { box-shadow: 0 0 0 2px var(--panel-bg), 0 0 0 4px var(--c), 0 0 0 7px color-mix(in srgb, var(--c) 30%, transparent); }
.face .eye { background: var(--c); box-shadow: 0 0 0 2px var(--panel-bg); }
</style>
