<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { Brain, Download, Lock, Pencil, Plus, Trash2 } from 'lucide-vue-next'
import { store } from '../../store'
import { toast } from '../../toast'
import {
  addMemory, countLine, editMemory, EXPORT_URL, forgetEverything, forgetMemory, keepMemory, lastUsedLine, layerAbout, LEARN_CHOICES, lifeBars, lifeLine,
  loadYours, markShared, savedLine, setLearn, MAX_LENGTH, type Learn, type YourMemory, type YoursPage,
} from '../../memory'
import { threadPath } from '../../threads'
import { Button } from '@/components/ui/button'
import { EmptyState } from '@/components/ui/empty-state'
import { Switch } from '@/components/ui/switch'
import { Textarea } from '@/components/ui/textarea'
import { confirmAction } from '@/components/ui/confirm'
import MoveMenu from './MoveMenu.vue'

// Memory › Yours (memory, slice 2; step 11 of mockups/cowork/memory.html): your own memory, which only you see. What you told agents and what
// they learned in your direct messages; where each was learned and last used; the switch that lets one go into shared threads you start; the
// lessons waiting for you; your switch "What agents learn about you"; Export mine and Forget everything about me. Forgetting deletes the text.
const emit = defineEmits<{ changed: [] }>()
const router = useRouter()
const page = ref<YoursPage | null>(null), error = ref<string | null>(null)
async function load() {
  try { page.value = await loadYours(store.meId); error.value = null } catch (e) { page.value = null; error.value = e instanceof Error ? e.message : 'Try again.' }
}
watch(() => store.memoryVersion, load, { immediate: true })

const busy = ref(false), editing = ref<string | null>(null), draft = ref(''), adding = ref(false), newText = ref('')
async function act(run: () => Promise<unknown>, said?: string) {
  if (busy.value) return false
  busy.value = true
  try { await run(); if (said) toast(said); await load(); emit('changed'); return true } catch (e) { toast(e instanceof Error ? e.message : 'Try again.'); return false } finally { busy.value = false }
}
const summary = computed(() => page.value?.summary ?? null)
function startEdit(m: YourMemory) { editing.value = m.memory.id; draft.value = m.memory.text }
async function saveEdit(m: YourMemory) { if (await act(() => editMemory(m.memory.id, draft.value.trim()))) editing.value = null }
async function forget(m: YourMemory) {
  if (!(await confirmAction({ title: 'Forget this memory?', subject: m.memory.text, body: 'No agent starts with it again, and its text is deleted, so it can\'t be brought back.', confirmLabel: 'Forget it', destructive: true }))) return
  await act(() => forgetMemory(m.memory.id), 'Forgotten for good.')
}
async function forgetAll() {
  if (!(await confirmAction({ title: 'Forget everything about you?', body: 'Every memory of yours, and every lesson waiting for you, is forgotten and its text deleted. Agents start your next threads knowing nothing about you.', confirmLabel: 'Forget everything', destructive: true }))) return
  await act(forgetEverything, 'Everything about you is forgotten.')
}
async function add() {
  if (!newText.value.trim()) return
  if (await act(() => addMemory('person', store.meId, newText.value.trim()))) { newText.value = ''; adding.value = false }
}
const learnHelp: Record<Learn, string> = {
  ask: 'A lesson an agent learns about you, in your direct messages, waits here for you to keep or drop.',
  keep: 'Kept straight away; each save shows to you, with Undo.',
  never: 'Agents keep nothing they learn about you. What you tell them ("from now on…") is still kept, with Undo.',
}
// Export mine: the server sends it as a file (my-memory.json), so the page stays where it is
function exportMine() { const link = document.createElement('a'); link.href = EXPORT_URL; link.download = 'my-memory.json'; link.click() }
const by = (m: YourMemory) => m.memory.kind === 'told' ? 'told by you' : `learned by ${m.memory.savedBy.name ?? 'an agent'}`
const openUsed = (m: YourMemory) => { const u = m.lastUsed; if (u?.threadId != null && u.channelId != null) router.push(threadPath(u.channelId, u.threadId)) }
</script>
<template>
  <p v-if="error" class="text-[13px] text-error-text">{{ error }}</p>
  <template v-if="summary && page">
    <div class="mb-3 grid gap-1">
      <h3 class="m-0 text-[15px] font-semibold" data-testid="memory-layer-title">Your memory</h3>
      <p class="m-0 max-w-[68ch] text-[13px] text-muted">{{ layerAbout('person', '') }}</p>
      <div class="mt-1 flex flex-wrap items-center gap-1.5">
        <span class="mr-auto text-[12px] text-muted" data-testid="memory-count">{{ countLine(summary) }}</span>
        <Button v-if="!adding" size="sm" variant="outline" class="gap-1" data-testid="memory-add" @click="adding = true"><Plus :size="14" aria-hidden="true" />Add a memory</Button>
        <Button size="sm" variant="ghost" class="gap-1" data-testid="memory-export" @click="exportMine"><Download :size="14" aria-hidden="true" />Export mine</Button>
        <Button size="sm" variant="ghost" class="gap-1" :disabled="busy" data-testid="memory-forget-all" @click="forgetAll"><Trash2 :size="14" aria-hidden="true" />Forget everything about me</Button>
      </div>
    </div>

    <div v-if="adding" class="mb-3 grid gap-1.5 rounded-card border border-border bg-card-bg p-3" data-testid="memory-add-form">
      <Textarea :model-value="newText" class="min-h-16 text-[13.5px]" :maxlength="MAX_LENGTH" aria-label="What to remember"
        placeholder="How you like to be worked with, like: three findings at most in a review, most severe first." data-testid="memory-add-text" @update:model-value="v => newText = String(v)" />
      <div class="flex items-center gap-1.5">
        <Button size="sm" :disabled="busy || !newText.trim()" data-testid="memory-add-save" @click="add">Remember</Button>
        <Button size="sm" variant="ghost" @click="adding = false; newText = ''">Cancel</Button>
        <span class="ml-auto text-[11.5px] text-muted">told by you · {{ newText.length }} / {{ MAX_LENGTH }}</span>
      </div>
    </div>

    <section v-if="page.waiting.length" class="mb-4 grid gap-1" data-testid="memory-waiting">
      <h4 class="m-0 flex items-center gap-1.5 text-[12px] font-semibold tracking-[0.04em] text-muted uppercase">Waiting for you <span class="rounded-full bg-text/8 px-1.5 text-[11px]">{{ page.waiting.length }}</span></h4>
      <div v-for="m in page.waiting" :key="m.memory.id" class="grid grid-cols-[16px_minmax(0,1fr)_auto] items-start gap-2.5 rounded-card border border-dashed border-border px-3 py-2.5" data-testid="memory-waiting-row" :data-memory="m.memory.id">
        <Brain :size="16" class="mt-0.5 text-accent-text" aria-hidden="true" />
        <div class="grid min-w-0 gap-1">
          <div class="text-[13.5px] break-words">{{ m.memory.text }}</div>
          <div class="text-[12px] text-muted">{{ savedLine(by(m), m.memory.createdAt) }}<template v-if="m.learnedIn.length"> · learned in {{ m.learnedIn.join(', ') }}</template></div>
          <div v-if="m.memory.how" class="text-[12.5px] text-muted">How {{ m.memory.savedBy.name ?? 'it' }} knows: {{ m.memory.how }}</div>
        </div>
        <div class="flex gap-1">
          <Button size="sm" class="h-7 px-2.5 text-xs" :disabled="busy" data-testid="memory-keep" @click="act(() => keepMemory(m.memory.id), 'Kept, in your own memory.')">Keep</Button>
          <Button size="sm" variant="ghost" class="h-7 px-2 text-xs" :disabled="busy" data-testid="memory-drop" @click="act(() => forgetMemory(m.memory.id), 'Dropped. Its text is deleted.')">Drop</Button>
        </div>
      </div>
    </section>

    <EmptyState v-if="!page.memories.length" bordered :icon="Brain" title="Nothing yet" description="Say “from now on…” to an agent, or add one here. Only you will ever see it." />
    <div v-for="m in page.memories" :key="m.memory.id" class="grid grid-cols-[16px_minmax(0,1fr)_auto] items-start gap-2.5 border-b border-border px-1 py-3 last:border-b-0" data-testid="memory-row" :data-memory="m.memory.id" :data-kind="m.memory.kind">
      <Brain :size="16" class="mt-0.5 text-accent-text" aria-hidden="true" />
      <div class="grid min-w-0 grid-cols-[minmax(0,1fr)] gap-1">
        <template v-if="editing === m.memory.id">
          <Textarea :model-value="draft" class="min-h-14 text-[13.5px]" :maxlength="MAX_LENGTH" aria-label="The memory" data-testid="memory-edit-text" @update:model-value="v => draft = String(v)" />
          <div class="flex items-center gap-1.5">
            <Button size="sm" :disabled="busy || !draft.trim()" data-testid="memory-edit-save" @click="saveEdit(m)">Save</Button>
            <Button size="sm" variant="ghost" @click="editing = null">Cancel</Button>
          </div>
        </template>
        <div v-else class="text-[13.5px] break-words text-text" data-testid="memory-text">{{ m.memory.text }}</div>
        <div class="flex flex-wrap items-center gap-x-2.5 gap-y-1 text-[12px] text-muted">
          <span class="rounded-full bg-text/8 px-1.5 text-[11px] text-text" data-testid="memory-kind">{{ m.memory.kind }}</span>
          <span>{{ savedLine(by(m), m.memory.createdAt) }}</span>
          <span v-if="m.learnedIn.length" data-testid="memory-learned-in">learned in {{ m.learnedIn.join(', ') }}</span>
          <span class="inline-flex items-center gap-1.5" data-testid="memory-life">
            <span v-if="lifeBars(m.memory) != null" class="inline-flex gap-[2px]" aria-hidden="true">
              <i v-for="i in 5" :key="i" class="block h-[6px] w-[10px] rounded-[2px]" :class="i <= (lifeBars(m.memory) ?? 0) ? ((m.memory.daysLeft ?? 0) <= 2 ? 'bg-idle' : 'bg-running') : 'bg-text/12'" />
            </span>{{ lifeLine(m.memory) }}
          </span>
        </div>
        <div class="flex flex-wrap items-center gap-x-3 gap-y-1 text-[12px]">
          <label class="flex cursor-pointer items-center gap-2 text-text">
            <Switch :model-value="m.shared" :disabled="busy" aria-label="Fine in shared threads I start" data-testid="memory-shared" @update:model-value="v => act(() => markShared(m.memory.id, !!v))" />
            Fine in shared threads I start
          </label>
          <button v-if="m.lastUsed?.threadId != null" type="button" class="max-w-full cursor-pointer truncate border-0 bg-transparent p-0 text-[12px] text-accent-text hover:underline" data-testid="memory-last-used" @click="openUsed(m)">{{ lastUsedLine(m.lastUsed) }}</button>
          <span v-else class="text-muted" data-testid="memory-last-used">{{ lastUsedLine(m.lastUsed) }}</span>
        </div>
        <div v-if="m.memory.how" class="text-[12.5px] text-muted" data-testid="memory-how">How {{ m.memory.savedBy.name ?? 'it' }} knows: {{ m.memory.how }}</div>
      </div>
      <div v-if="editing !== m.memory.id" class="flex items-center gap-0.5">
        <MoveMenu :memory-id="m.memory.id" size="row" note="Only you see it until it moves" @moved="load(); emit('changed')" />
        <Button variant="toolbar-icon" size="toolbar" title="Edit" aria-label="Edit" data-testid="memory-row-edit" @click="startEdit(m)"><Pencil :size="14" /></Button>
        <Button variant="toolbar-icon" size="toolbar" title="Forget" aria-label="Forget" data-testid="memory-forget" @click="forget(m)"><Trash2 :size="14" /></Button>
      </div>
    </div>

    <section class="mt-5 grid gap-3 rounded-card border border-border bg-card-bg p-3.5" data-testid="memory-your-switches">
      <h4 class="m-0 flex items-center gap-1.5 text-[13.5px] font-semibold"><Lock :size="14" aria-hidden="true" />Your switches</h4>
      <div class="grid gap-1.5">
        <div class="text-[13px] font-medium">What agents learn about you</div>
        <p class="m-0 text-[12.5px] text-muted">What you tell them (“from now on…”) is always kept, with Undo. This is for what they work out on their own.</p>
        <div class="inline-flex w-fit flex-wrap gap-0.5 rounded-btn border border-border p-0.5" role="group" aria-label="What agents learn about you" data-testid="memory-learn">
          <button v-for="c in LEARN_CHOICES" :key="c.value" type="button" class="cursor-pointer rounded-[5px] border-0 px-2.5 py-1 text-[12.5px]"
            :class="page.learn === c.value ? 'bg-text/10 font-medium text-text' : 'bg-transparent text-muted hover:text-text'" :aria-pressed="page.learn === c.value" :data-learn="c.value"
            :disabled="busy" @click="act(() => setLearn(c.value))">{{ c.label }}</button>
        </div>
        <p class="m-0 text-[12.5px] text-muted" data-testid="memory-learn-help">{{ learnHelp[page.learn] }}</p>
      </div>
      <div class="grid gap-1">
        <div class="text-[13px] font-medium">Shared threads</div>
        <p class="m-0 text-[12.5px] text-muted">A memory of yours goes into a shared thread only if you mark it, only in work you give, and only where everyone there may see where it was learned: anyone there could ask the agent what it was told. Your direct messages always use all of them.</p>
      </div>
    </section>
  </template>
</template>
