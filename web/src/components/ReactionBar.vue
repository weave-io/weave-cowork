<script setup lang="ts">
import { computed } from 'vue'
import { SmilePlus } from 'lucide-vue-next'
import type { Post } from '../types'
import { memberById, store } from '../store'
import { SIGNALS, onlyAgent, whoReacted } from '../reactions'
import MemberAvatar from './MemberAvatar.vue'
import ReactionPicker from './ReactionPicker.vue'
import EmojiGlyph from './EmojiGlyph.vue'

// A post's reactions (everyday conversation, slice 1): each emoji once, as a chip with how many; yours are tinted. A chip only an agent added
// shows the agent instead of a count: its 👀 says it took the work.
const props = defineProps<{ post: Post; signals?: boolean }>()
const emit = defineEmits<{ react: [emoji: string] }>()
const reactions = computed(() => props.post.reactions ?? [])
// on an agent's answer, a signal's chip also says what it does
const title = (r: { emoji: string; memberIds: number[] }) => {
  const s = props.signals ? SIGNALS.find(x => x.emoji === r.emoji) : null
  return whoReacted(r, store.meId, memberById) + (s ? ` · ${r.emoji} ${s.does}` : '')
}
</script>
<template>
  <div v-if="reactions.length" class="mt-1 flex flex-wrap items-center gap-1" data-testid="reactions">
    <button v-for="r in reactions" :key="r.emoji" type="button" :data-reaction="r.emoji" :data-mine="r.memberIds.includes(store.meId) || undefined"
      :title="title(r)" :aria-label="`${r.emoji} by ${whoReacted(r, store.meId, memberById)}`" :aria-pressed="r.memberIds.includes(store.meId)"
      class="inline-flex h-6 cursor-pointer items-center gap-1 rounded-full border px-[7px] text-[12.5px] transition-colors"
      :class="r.memberIds.includes(store.meId) ? 'border-accent/55 bg-accent-dim' : 'border-border bg-text/4 hover:border-border-strong'"
      @click="emit('react', r.emoji)">
      <EmojiGlyph :emoji="r.emoji" />
      <MemberAvatar v-if="onlyAgent(r, memberById)" :member="onlyAgent(r, memberById)" size="xs" class="!size-[15px] !text-[7px]" data-testid="reaction-agent" />
      <span v-else class="text-[12px] tabular-nums" :class="r.memberIds.includes(store.meId) ? 'text-accent-text' : 'text-muted'">{{ r.memberIds.length }}</span>
    </button>
    <ReactionPicker :signals="signals" @pick="e => emit('react', e)">
      <button type="button" aria-label="Add a reaction" data-testid="reaction-add"
        class="inline-flex h-6 cursor-pointer items-center rounded-full border border-dashed border-border px-1.5 text-muted transition-colors hover:border-border-strong hover:text-text">
        <SmilePlus :size="13" aria-hidden="true" />
      </button>
    </ReactionPicker>
  </div>
</template>
