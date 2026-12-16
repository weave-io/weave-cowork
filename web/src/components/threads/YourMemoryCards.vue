<script setup lang="ts">
import { ref, watch } from 'vue'
import { Brain, EyeOff, Pencil } from 'lucide-vue-next'
import { memberById, store } from '../../store'
import { toast } from '../../toast'
import { editMemory, forgetMemory, keepMemory, loadYourCards, markShared, yourCardLine, MAX_LENGTH, type YourCard } from '../../memory'
import { Button } from '@/components/ui/button'
import { Switch } from '@/components/ui/switch'
import { Textarea } from '@/components/ui/textarea'

// Saves to your own memory in this thread (memory, slice 2; steps 2 and 6 of mockups/cowork/memory.html): only you see these cards, and nobody
// else learns a save happened. What you told an agent is kept with Undo; a lesson an agent learned about you waits for you (Ask me first). Undo
// and Drop forget it for good: its text is deleted. The switch lets it go into shared threads you start.
const props = defineProps<{ rootId: number }>()
const cards = ref<YourCard[]>([])
async function load() {
  try { cards.value = (await loadYourCards(props.rootId)).cards } catch { cards.value = [] }
}
watch(() => [props.rootId, store.memoryVersion, store.feed.thread?.replies.length ?? 0], load, { immediate: true })

const busy = ref(false), editing = ref<string | null>(null), draft = ref('')
async function act(run: () => Promise<unknown>, said?: string) {
  if (busy.value) return false
  busy.value = true
  try { await run(); if (said) toast(said); await load(); return true } catch (e) { toast(e instanceof Error ? e.message : 'Try again.'); return false } finally { busy.value = false }
}
const agent = (c: YourCard) => memberById(c.agentId)?.displayName ?? 'An agent'
function edit(c: YourCard) { draft.value = c.text; editing.value = c.id }
async function save(c: YourCard) { if (await act(() => editMemory(c.id, draft.value.trim()))) editing.value = null }
</script>
<template>
  <div v-for="c in cards" :key="c.id" class="my-1.5 ml-[54px] grid max-w-[560px] grid-cols-[16px_minmax(0,1fr)] gap-2.5 rounded-card border border-dashed px-3 py-2.5 text-[13px]"
    :class="c.state === 'forgotten' && 'opacity-75'"
    style="border-color: color-mix(in srgb, var(--accent) 45%, var(--border)); background: color-mix(in srgb, var(--accent) 5%, var(--card-bg))"
    data-testid="your-memory-card" :data-state="c.state" :data-memory="c.id">
    <Brain :size="16" class="mt-px text-accent-text" aria-hidden="true" />
    <div class="grid min-w-0 gap-1">
      <div class="flex flex-wrap items-center gap-1.5 text-[12.5px] text-muted" data-testid="your-memory-card-line">
        <span><template v-if="c.state === 'forgotten'">Forgotten · </template>{{ yourCardLine(agent(c), c) }}</span>
        <span class="rounded-full bg-text/8 px-1.5 text-[11px] text-text">{{ c.kind }}</span>
        <span class="inline-flex items-center gap-1 rounded-full bg-text/8 px-1.5 text-[11px] text-text"><EyeOff :size="11" aria-hidden="true" />only you see this</span>
      </div>
      <template v-if="editing === c.id">
        <Textarea :model-value="draft" class="min-h-14 text-[13.5px]" :maxlength="MAX_LENGTH" aria-label="The memory" @update:model-value="v => draft = String(v)" />
        <div class="flex items-center gap-1.5">
          <Button size="sm" class="h-7 px-2.5 text-xs" :disabled="busy || !draft.trim()" @click="save(c)">Save</Button>
          <Button size="sm" variant="ghost" class="h-7 px-2.5 text-xs" @click="editing = null">Cancel</Button>
          <span class="ml-auto text-[11.5px] text-muted">{{ draft.length }} / {{ MAX_LENGTH }}</span>
        </div>
      </template>
      <div v-else-if="c.state === 'forgotten'" class="text-[13px] text-muted italic">Its text is deleted.</div>
      <div v-else class="text-[13.5px] break-words text-text" data-testid="your-memory-card-text">{{ c.text }}</div>
      <div v-if="c.how && c.state !== 'forgotten'" class="text-[12.5px] text-muted">How {{ agent(c) }} knows: {{ c.how }}</div>
      <p v-if="c.state !== 'forgotten'" class="m-0 text-[12.5px] text-muted" data-testid="your-memory-card-note">
        {{ c.direct ? 'From your direct message, so it can only go to your own memory.' : 'Your own memory: nobody else in this thread sees this card or that anything was saved.' }}
        {{ c.state === 'suggested' ? 'You asked to be asked first.' : '' }}
      </p>
      <label v-if="c.state === 'kept' || c.state === 'suggested'" class="flex w-fit cursor-pointer items-center gap-2 text-[12.5px] text-text">
        <Switch :model-value="c.shared" :disabled="busy" aria-label="Also in shared threads I start" data-testid="your-memory-shared" @update:model-value="v => act(() => markShared(c.id, !!v))" />
        Also in shared threads I start
      </label>
      <div v-if="editing !== c.id && (c.state === 'kept' || c.state === 'suggested')" class="mt-0.5 flex flex-wrap items-center gap-1.5">
        <template v-if="c.state === 'suggested'">
          <Button size="sm" class="h-7 px-2.5 text-xs" :disabled="busy" data-testid="your-memory-keep" @click="act(() => keepMemory(c.id), 'Kept, in your own memory.')">Keep</Button>
          <Button size="sm" variant="ghost" class="h-7 px-2 text-xs" :disabled="busy" data-testid="your-memory-drop" @click="act(() => forgetMemory(c.id), 'Dropped. Its text is deleted.')">Drop</Button>
        </template>
        <Button v-else size="sm" variant="outline" class="h-7 px-2.5 text-xs" :disabled="busy" data-testid="your-memory-undo" @click="act(() => forgetMemory(c.id), 'Forgotten for good.')">Undo</Button>
        <Button size="sm" variant="ghost" class="h-7 gap-1 px-2 text-xs" :disabled="busy" @click="edit(c)"><Pencil :size="12" aria-hidden="true" />Edit</Button>
      </div>
    </div>
  </div>
</template>
