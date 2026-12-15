<script setup lang="ts">
import { computed, ref } from 'vue'
import { Check, X } from 'lucide-vue-next'
import { post, put } from '@/api'
import { loadCanvas } from '@/canvases'
import { memberById, store } from '@/store'
import { avatarColor } from '@/avatarColors'
import { toast } from '@/toast'
import type { DocumentSuggestion } from '@/canvas/document-kind'
import { Button } from '@/components/ui/button'
import MemberAvatar from '../../MemberAvatar.vue'
import { changeWords } from './suggestions'

// Suggestions in a document (writing together): an agent's, or a person's from their suggesting mode. Each says what it changes ("adds …",
// "… becomes …"), in its author's colour, with Accept (the change is made as the author's, accepted by you) and Reject. Anyone who sees the
// thread may answer someone else's; your own you may withdraw. "Let researcher write directly" lets that agent change this document without
// suggesting; it's taken back from the canvas's ⋯ menu.
const props = defineProps<{ canvasId: number; suggestions: DocumentSuggestion[]; writers: number[]; editable: boolean; markdown: boolean }>()
const busy = ref<number | null>(null)
const agents = computed(() => [...new Set(props.suggestions.map(s => s.by))].filter(id => memberById(id)?.kind === 'agent' && !props.writers.includes(id)))
const handle = (id: number) => { const m = memberById(id); return !m ? 'someone' : m.kind === 'agent' ? m.handle : id === store.meId ? 'You' : m.displayName.split(' ')[0] }
const mine = (s: DocumentSuggestion) => s.by === store.meId

async function decide(n: number, how: 'accept' | 'reject') {
  busy.value = n
  try { await post(`/canvases/${props.canvasId}/suggestions/${n}/${how}`, {}); void loadCanvas(props.canvasId, null, true) }
  catch (e) { toast(e instanceof Error ? e.message : 'Couldn\'t do that. Try again.') }
  finally { busy.value = null }
}
async function letWrite(agent: number) {
  try {
    await put(`/canvases/${props.canvasId}/writers/${agent}`, { allowed: true })
    toast(`${handle(agent)} writes directly in this document now. Its changes show at once, as its own.`)
    void loadCanvas(props.canvasId, null, true)
  } catch (e) { toast(e instanceof Error ? e.message : 'Couldn\'t do that. Try again.') }
}
</script>
<template>
  <div v-if="suggestions.length" class="mb-2 grid max-h-[40%] shrink-0 gap-1.5 overflow-auto" data-testid="document-suggestions">
    <div v-for="s in suggestions" :key="s.number" class="sug flex flex-wrap items-center gap-x-2 gap-y-1 rounded-[8px] border px-2.5 py-1.5 text-[12.5px]"
      :style="{ '--c': avatarColor(s.by) }" data-testid="document-suggestion" :data-number="s.number">
      <MemberAvatar :member="memberById(s.by)" size="xs" />
      <b class="font-semibold">{{ handle(s.by) }}</b><span class="text-muted">{{ mine(s) ? 'suggest' : 'suggests' }}</span>
      <span class="min-w-0 flex-1 basis-[240px]" data-testid="document-suggestion-change">
        <template v-for="(part, i) in changeWords(s, markdown)" :key="i"><del v-if="part.kind === 'old'" class="old">{{ part.text }}</del><ins v-else-if="part.kind === 'new'" class="new">{{ part.text }}</ins><span v-else class="text-muted">{{ part.text === ' → ' ? part.text : ` ${part.text} ` }}</span></template>
      </span>
      <span v-if="editable" class="ml-auto flex items-center gap-1">
        <Button v-if="mine(s)" variant="ghost" size="sm" class="h-6 gap-1 px-2 text-[12px]" :disabled="busy === s.number" data-testid="document-suggestion-withdraw" @click="decide(s.number, 'reject')"><X :size="12" />Withdraw</Button>
        <template v-else>
          <Button size="sm" class="h-6 gap-1 px-2 text-[12px]" :disabled="busy === s.number" data-testid="document-suggestion-accept" @click="decide(s.number, 'accept')"><Check :size="12" />Accept</Button>
          <Button variant="ghost" size="sm" class="h-6 gap-1 px-2 text-[12px]" :disabled="busy === s.number" data-testid="document-suggestion-reject" @click="decide(s.number, 'reject')"><X :size="12" />Reject</Button>
        </template>
      </span>
    </div>
    <div v-if="editable && agents.length" class="flex flex-wrap gap-x-3 px-1 text-[12px] text-muted">
      <button v-for="a in agents" :key="a" type="button" class="cursor-pointer border-0 bg-transparent p-0 text-accent-text hover:underline" data-testid="document-let-write" :data-agent="a" @click="letWrite(a)">
        Let {{ handle(a) }} write directly here</button>
    </div>
  </div>
</template>
<style scoped>
.sug { border-color: color-mix(in srgb, var(--c) 40%, var(--border)); background: color-mix(in srgb, var(--c) 6%, transparent); }
.old { color: var(--error-text); text-decoration-thickness: 1px; }
.new { text-decoration: none; background: color-mix(in srgb, var(--c) 16%, transparent); border-radius: 3px; padding: 0 2px; }
</style>
