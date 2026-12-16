<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { get } from '../api'
import { memberById } from '../store'
import { formatTime } from '@/lib/format'
import { wordDiff, type DiffPart } from '../edits'
import AppDialog from './AppDialog.vue'

// A message's edit history (everyday conversation, slice 3): every version, newest first, each with what changed from the one before and
// which agents were told. Everyone who can see the message can see this.
const props = defineProps<{ postId: number; author: string; /** where the message is, as people read it: "#checkout-app", "the conversation with researcher" */ channel: string }>()
const emit = defineEmits<{ close: [] }>()
interface Version { edited: boolean; body: string; at: number; by: number | null; toldAgentIds: number[] }
const shown = ref<{ v: Version; parts: DiffPart[] }[] | null>(null)
const error = ref('')
onMounted(async () => {
  try {
    const versions = (await get<{ versions: Version[] }>(`/posts/${props.postId}/history`)).versions
    shown.value = versions.map((v, i) => ({ v, parts: i === 0 ? [{ text: v.body, kind: 'same' as const }] : wordDiff(versions[i - 1].body, v.body) })).reverse()
  } catch (e: any) { error.value = e?.message ?? "Couldn't load its history. Try again." }
})
const told = (v: Version) => v.toldAgentIds.length ? ` · ${v.toldAgentIds.map(id => memberById(id)?.displayName ?? 'an agent').join(', ')} ${v.toldAgentIds.length === 1 ? 'was' : 'were'} told` : ''
</script>
<template>
  <AppDialog title="Edit history" :description="`${author}'s message in ${channel}. Everyone who can see the message can see its history.`" wide @close="emit('close')">
    <div v-if="error" class="text-[13px] text-error-text">{{ error }}</div>
    <div v-else-if="!shown" class="text-[13px] text-muted">Loading…</div>
    <div v-else class="grid gap-2.5" data-testid="edit-history">
      <div v-for="(s, i) in shown" :key="i" class="grid gap-1 rounded-card border border-border px-3 py-2.5" data-testid="edit-version">
        <div class="text-[12.5px] text-muted"><b class="font-medium text-text">{{ s.v.edited ? 'Edited' : 'Sent' }}</b> {{ formatTime(s.v.at) }}{{ told(s.v) }}</div>
        <div class="text-[13.5px] whitespace-pre-wrap" :class="!s.v.edited && i > 0 && 'text-muted'"><template v-for="(p, j) in s.parts" :key="j"><ins v-if="p.kind === 'added'" class="rounded-[3px] bg-running/18 px-0.5 text-text no-underline">{{ p.text }}</ins><del v-else-if="p.kind === 'removed'" class="rounded-[3px] bg-error/16 px-0.5 text-muted">{{ p.text }}</del><span v-else>{{ p.text }}</span></template></div>
      </div>
      <p class="m-0 text-[12.5px] text-muted">Removing a mention in an edit doesn't stop the agent: react 🛑 on its answer, or reply.</p>
    </div>
  </AppDialog>
</template>
