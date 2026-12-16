<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { Brain, GitMerge, Menu, Pencil, Plus, Trash2 } from 'lucide-vue-next'
import { store } from '../store'
import { isPhone, navOpen } from '../layout'
import { toast } from '../toast'
import {
  addMemory, countLine, editMemory, forgetMemory, fromLine, goneForGood, keepMemory, layerAbout, layerTitle, lifeBars, lifeLine, loadLayer, loadLayers, memoryTabs, possessive, restoreMemory, savedLine,
  MAX_LENGTH, type LayerPage, type LayerSummary, type MemoryItem, type MemoryLayer, type WaitingMemory,
} from '../memory'
import { threadPath } from '../threads'
import YourMemory from '../components/memory/YourMemory.vue'
import MoveMenu from '../components/memory/MoveMenu.vue'
import { Button } from '@/components/ui/button'
import { EmptyState } from '@/components/ui/empty-state'
import { Textarea } from '@/components/ui/textarea'

// Memory (memory, slices 1 to 4; steps 5, 9, 11 and 12 of mockups/cowork/memory.html): the layers this person may see. Yours first (only you ever
// see it: <YourMemory>), a tab per project they see, a tab per private channel or group message they're in that has memories, Agents with
// a picker of the agents they see, then Lumen Labs' (everyone's; only admins keep what waits there, such as a lesson learned in two projects). Told and learned memories, the days of use a learned one has left, where it was learned (only if they may see
// that thread), and how whoever saved it knows. Anyone in a project edits or forgets its memories; leads and admins add to it; only whoever
// answers for an agent changes its own memory.
const route = useRoute(), router = useRouter()
const layers = ref<LayerSummary[]>([]), loaded = ref(false), mode = ref<'on' | 'paused' | 'off'>('on')
const tabs = computed(() => memoryTabs(layers.value))
const agents = computed(() => layers.value.filter(l => l.layer === 'agent'))
const tab = ref<string>(typeof route.query.tab === 'string' ? route.query.tab : '')
const agentId = ref<number | null>(typeof route.query.agent === 'string' && Number(route.query.agent) ? Number(route.query.agent) : null)
const page = ref<LayerPage | null>(null), pageError = ref<string | null>(null)

const selected = computed<{ layer: MemoryLayer; ownerId: number } | null>(() => {
  if (tab.value === 'server') return { layer: 'server', ownerId: 0 }
  if (tab.value === 'agents') { const a = agents.value.find(x => x.ownerId === agentId.value) ?? agents.value[0]; return a ? { layer: 'agent', ownerId: a.ownerId } : null }
  const m = /^(project|channel)-(\d+)$/.exec(tab.value)
  return m ? { layer: m[1] as MemoryLayer, ownerId: Number(m[2]) } : null
})

async function loadAll() {
  try { const l = await loadLayers(); layers.value = l.layers; mode.value = l.mode ?? 'on' } catch { layers.value = [] }
  loaded.value = true
  if (!tabs.value.some(t => t.key === tab.value)) tab.value = tabs.value[0]?.key ?? ''
}
async function loadPage() {
  const s = selected.value
  if (!s) { page.value = null; return }
  try { page.value = await loadLayer(s.layer, s.ownerId); pageError.value = null } catch (e) { page.value = null; pageError.value = e instanceof Error ? e.message : 'Try again.' }
}
onMounted(loadAll)
watch(selected, loadPage, { immediate: true, deep: true })
watch(() => store.memoryVersion, async () => { await loadAll(); await loadPage() })
watch([tab, agentId], ([t, a]) => {
  const query = { ...route.query, tab: t || undefined, agent: t === 'agents' && a != null ? String(a) : undefined }
  if (String(route.query.tab ?? '') !== String(query.tab ?? '') || String(route.query.agent ?? '') !== String(query.agent ?? '')) router.replace({ query })
})

const summary = computed(() => page.value?.summary ?? null)
const editing = ref<string | null>(null), draft = ref(''), adding = ref(false), newText = ref(''), busy = ref(false)
async function act(run: () => Promise<unknown>) {
  if (busy.value) return false
  busy.value = true
  try { await run(); return true } catch (e) { toast(e instanceof Error ? e.message : 'Try again.'); return false } finally { busy.value = false }
}
function startEdit(m: MemoryItem) { editing.value = m.id; draft.value = m.text }
async function saveEdit(m: MemoryItem) { if (await act(() => editMemory(m.id, draft.value.trim()))) { editing.value = null; await loadPage() } }
async function forget(m: MemoryItem) {
  if (!(await act(() => forgetMemory(m.id)))) return
  await loadPage()
  // a channel's memory (like yours) keeps its text out of the events: forgetting it deletes it, so there's no Undo
  if (goneForGood(m.layer)) { toast('Forgot it, for good: its text is deleted.'); await loadAll(); return }
  toast('Forgot it. No agent starts with it again.', { label: 'Undo', run: () => { act(() => restoreMemory(m.id)).then(loadPage) } })
}
async function add() {
  const s = selected.value
  if (!s || !newText.value.trim()) return
  if (await act(() => addMemory(s.layer, s.ownerId, newText.value.trim()))) { newText.value = ''; adding.value = false; await loadPage(); await loadAll() }
}
// what waits to be kept: Keep (for a lesson learned in two projects, "Make it Lumen Labs'", which replaces both) or drop it
async function keep(w: WaitingMemory) {
  if (await act(() => keepMemory(w.memory.id))) { toast(w.learnedInTwoProjects ? `It's ${possessive(summary.value?.name ?? 'the server')} now: every project starts with it.` : 'Kept.'); await loadPage(); await loadAll() }
}
async function drop(w: WaitingMemory) {
  if (await act(() => forgetMemory(w.memory.id))) { toast(w.learnedInTwoProjects ? 'Kept in the projects. It won\'t be suggested again.' : 'Dropped.'); await loadPage() }
}
const waitingFor = computed(() => summary.value?.layer === 'server' ? 'Waiting for an admin' : 'Waiting for a lead')
const movable = (layer: MemoryLayer) => layer === 'project'
const by = (m: MemoryItem) => m.kind === 'told' ? (m.toldBy?.name ?? m.savedBy.name) : m.savedBy.name
const openThread = (m: MemoryItem) => { if (m.threadId != null && m.channelId != null) router.push(threadPath(m.channelId, m.threadId)) }
</script>
<template>
  <main class="flex min-h-0 min-w-0 flex-1 flex-col" data-testid="memory-view">
    <header class="flex h-12 shrink-0 items-center gap-2.5 border-b border-border px-3 sm:px-4">
      <Button v-if="isPhone" variant="toolbar-icon" size="toolbar-lg" aria-label="Open menu" data-testid="phone-menu" @click="navOpen = true"><Menu :size="18" /></Button>
      <h2 class="m-0 flex items-center gap-1.5 text-[14px] font-medium whitespace-nowrap"><Brain :size="16" class="text-muted" aria-hidden="true" />Memory</h2>
      <span v-if="!isPhone" class="truncate text-[13px] text-muted">What agents carry from one thread to the next</span>
    </header>
    <div class="thin-scrollbar min-h-0 flex-1 overflow-auto">
      <div class="mx-auto max-w-[820px] px-3 pt-2 pb-6 sm:px-[18px]">
        <p v-if="mode !== 'on'" class="mb-3 flex items-center gap-2 rounded-card border px-3 py-2 text-[13px]" data-testid="memory-mode"
          style="border-color: color-mix(in srgb, var(--idle) 40%, var(--border)); background: color-mix(in srgb, var(--idle) 6%, var(--card-bg))">
          <Brain :size="15" class="shrink-0 text-idle" aria-hidden="true" />
          {{ mode === 'paused' ? 'Memory is paused on this server: what\'s kept stays, but agents don\'t start with it and nothing new is saved.' : 'Memory is off on this server: agents start with nothing and save nothing.' }}
        </p>
        <EmptyState v-if="loaded && !tabs.length" :icon="Brain" title="No memory to see yet" description="A project's memory shows here for the people in it; an agent's own for whoever sees the agent." />
        <div v-else class="thin-scrollbar mb-2.5 flex gap-0.5 overflow-x-auto border-b border-border" role="tablist">
          <button v-for="t in tabs" :key="t.key" type="button" role="tab" :aria-selected="tab === t.key" :data-tab="t.key" data-testid="memory-tab"
            class="-mb-px inline-flex shrink-0 cursor-pointer items-center gap-1.5 border-0 border-b-2 bg-transparent px-2.5 py-2 text-[13px] whitespace-nowrap"
            :class="tab === t.key ? 'border-accent font-medium text-text' : 'border-transparent text-muted'" @click="tab = t.key">
            {{ t.label }}<span v-if="t.count" class="rounded-full bg-text/8 px-1.5 text-[11px]">{{ t.count }}</span>
          </button>
        </div>

        <div v-if="tab === 'agents' && agents.length > 1" class="mb-3 inline-flex flex-wrap gap-0.5 rounded-btn border border-border p-0.5" role="group" aria-label="Agent" data-testid="memory-agent-picker">
          <button v-for="a in agents" :key="a.ownerId" type="button" class="cursor-pointer rounded-[5px] border-0 px-2.5 py-1 text-[12.5px]"
            :class="selected?.ownerId === a.ownerId ? 'bg-text/10 font-medium text-text' : 'bg-transparent text-muted hover:text-text'"
            :aria-pressed="selected?.ownerId === a.ownerId" :data-agent="a.ownerId" @click="agentId = a.ownerId">{{ a.name }}</button>
        </div>

        <YourMemory v-if="tab === 'yours'" @changed="loadAll" />
        <p v-if="pageError && tab !== 'yours'" class="text-[13px] text-error-text" data-testid="memory-error">{{ pageError }}</p>
        <template v-if="summary && page && tab !== 'yours'">
          <div class="mb-3 flex flex-wrap items-start gap-3">
            <div class="grid min-w-0 flex-1 gap-1">
              <h3 class="m-0 text-[15px] font-semibold" data-testid="memory-layer-title">{{ layerTitle(summary.layer, summary.name) }}</h3>
              <p class="m-0 max-w-[62ch] text-[13px] text-muted">{{ layerAbout(summary.layer, summary.name, summary.saves) }}</p>
              <span class="text-[12px] text-muted" data-testid="memory-count">{{ countLine(summary) }}</span>
            </div>
            <Button v-if="summary.canAdd && !adding" size="sm" variant="outline" class="gap-1" data-testid="memory-add" @click="adding = true"><Plus :size="14" aria-hidden="true" />Add a memory</Button>
          </div>

          <div v-if="adding" class="mb-3 grid gap-1.5 rounded-card border border-border bg-card-bg p-3" data-testid="memory-add-form">
            <Textarea :model-value="newText" class="min-h-16 text-[13.5px]" :maxlength="MAX_LENGTH" aria-label="What to remember"
              placeholder="One fact in a sentence or two, like: run a flaky test alone 20 times before changing code." data-testid="memory-add-text" @update:model-value="v => newText = String(v)" />
            <div class="flex items-center gap-1.5">
              <Button size="sm" :disabled="busy || !newText.trim()" data-testid="memory-add-save" @click="add">Remember</Button>
              <Button size="sm" variant="ghost" @click="adding = false; newText = ''">Cancel</Button>
              <span class="ml-auto text-[11.5px] text-muted">told by you · {{ newText.length }} / {{ MAX_LENGTH }}</span>
            </div>
          </div>

          <section v-if="page.waiting?.length" class="mb-4" data-testid="memory-waiting">
            <h4 class="m-0 mb-1 flex items-center gap-1.5 text-[12.5px] font-semibold text-muted">{{ waitingFor }}<span class="rounded-full bg-text/8 px-1.5 text-[11px] font-normal">{{ page.waiting.length }}</span></h4>
            <div v-for="w in page.waiting" :key="w.memory.id" class="mb-1.5 grid grid-cols-[16px_minmax(0,1fr)] items-start gap-2.5 rounded-card border border-dashed px-3 py-2.5 sm:grid-cols-[16px_minmax(0,1fr)_auto]"
              style="border-color: color-mix(in srgb, var(--idle) 45%, var(--border)); background: color-mix(in srgb, var(--idle) 5%, var(--card-bg))" data-testid="memory-suggestion" :data-memory="w.memory.id">
              <component :is="w.learnedInTwoProjects ? GitMerge : Brain" :size="16" class="mt-0.5 text-idle" aria-hidden="true" />
              <div class="grid min-w-0 gap-1">
                <div class="text-[13.5px] break-words text-text" data-testid="memory-text"><b v-if="w.learnedInTwoProjects" class="font-semibold">Learned in two projects. </b>{{ w.memory.text }}</div>
                <div v-if="w.takesThePlaceOf.length" class="flex flex-wrap gap-x-2.5 gap-y-1 text-[12px] text-muted">
                  <span v-for="f in w.takesThePlaceOf" :key="f.id" class="rounded-full border border-border px-1.5" data-testid="memory-suggestion-from">{{ fromLine(f) }}</span>
                </div>
                <div v-if="w.learnedInTwoProjects" class="text-[12px] text-muted">Making it {{ possessive(summary.name) }} replaces both project memories.</div>
                <div v-else class="flex flex-wrap gap-x-2.5 text-[12px] text-muted"><span>{{ w.memory.kind }}</span><span>suggested by {{ w.memory.savedBy.name ?? 'an agent' }}</span><span v-if="w.memory.how">· {{ w.memory.how }}</span></div>
              </div>
              <div class="col-span-2 flex flex-wrap gap-1.5 sm:col-span-1 sm:justify-end">
                <Button size="sm" class="h-7 px-2.5 text-xs" :disabled="busy" data-testid="memory-keep" @click="keep(w)">{{ w.learnedInTwoProjects ? `Make it ${possessive(summary.name)}` : 'Keep' }}</Button>
                <Button size="sm" variant="ghost" class="h-7 px-2.5 text-xs" :disabled="busy" data-testid="memory-drop" @click="drop(w)">{{ w.learnedInTwoProjects ? 'Keep in projects' : 'Drop' }}</Button>
              </div>
            </div>
          </section>

          <EmptyState v-if="!page.memories.length" bordered :icon="Brain" title="Nothing yet"
            :description="summary.layer === 'server' ? (summary.canAdd ? 'Add what every agent everywhere should know. Agents and people suggest; you keep what goes in.' : 'Admins keep what goes in. Agents and people suggest.') : summary.layer === 'project' ? 'Agents remember what they learn in this project\'s channels, with Undo.' : summary.layer === 'channel' ? 'Agents remember what they learn here, with Undo.' : `Only whoever answers for ${summary.name} adds to its own memory.`" />
          <div v-for="m in page.memories" :key="m.id" class="grid grid-cols-[16px_minmax(0,1fr)_auto] items-start gap-2.5 border-b border-border px-1 py-3 last:border-b-0" data-testid="memory-row" :data-memory="m.id" :data-kind="m.kind">
            <Brain :size="16" class="mt-0.5 text-accent-text" aria-hidden="true" />
            <div class="grid min-w-0 grid-cols-[minmax(0,1fr)] gap-1">
              <template v-if="editing === m.id">
                <Textarea :model-value="draft" class="min-h-14 text-[13.5px]" :maxlength="MAX_LENGTH" aria-label="The memory" data-testid="memory-edit-text" @update:model-value="v => draft = String(v)" />
                <div class="flex items-center gap-1.5">
                  <Button size="sm" :disabled="busy || !draft.trim()" data-testid="memory-edit-save" @click="saveEdit(m)">Save</Button>
                  <Button size="sm" variant="ghost" @click="editing = null">Cancel</Button>
                </div>
              </template>
              <div v-else class="text-[13.5px] break-words text-text" data-testid="memory-text">{{ m.text }}</div>
              <div class="flex flex-wrap items-center gap-x-2.5 gap-y-1 text-[12px] text-muted">
                <span class="rounded-full bg-text/8 px-1.5 text-[11px] text-text" data-testid="memory-kind">{{ m.kind }}</span>
                <span>{{ savedLine(by(m), m.createdAt) }}</span>
                <button v-if="m.threadTitle && m.channelId != null" type="button" class="max-w-full cursor-pointer truncate border-0 bg-transparent p-0 text-[12px] text-accent-text hover:underline" data-testid="memory-from" @click="openThread(m)">from “{{ m.threadTitle }}”</button>
                <span v-else-if="m.threadTitle" class="max-w-full truncate" data-testid="memory-from">from “{{ m.threadTitle }}”</span>
                <span class="inline-flex items-center gap-1.5" data-testid="memory-life">
                  <span v-if="lifeBars(m) != null" class="inline-flex gap-[2px]" aria-hidden="true">
                    <i v-for="i in 5" :key="i" class="block h-[6px] w-[10px] rounded-[2px]"
                      :class="i <= (lifeBars(m) ?? 0) ? ((m.daysLeft ?? 0) <= 2 ? 'bg-idle' : 'bg-running') : 'bg-text/12'" />
                  </span>{{ lifeLine(m) }}
                </span>
              </div>
              <div v-if="m.how" class="text-[12.5px] text-muted" data-testid="memory-how">How {{ m.savedBy.name ?? 'it' }} knows: {{ m.how }}</div>
            </div>
            <div v-if="summary.canChange && editing !== m.id" class="flex items-center gap-0.5">
              <MoveMenu v-if="movable(m.layer)" :memory-id="m.id" size="row" @moved="loadPage(); loadAll()" />
              <Button variant="toolbar-icon" size="toolbar" title="Edit" aria-label="Edit" data-testid="memory-row-edit" @click="startEdit(m)"><Pencil :size="14" /></Button>
              <Button variant="toolbar-icon" size="toolbar" title="Forget" aria-label="Forget" data-testid="memory-forget" @click="forget(m)"><Trash2 :size="14" /></Button>
            </div>
          </div>
        </template>
      </div>
    </div>
  </main>
</template>
