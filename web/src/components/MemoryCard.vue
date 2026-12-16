<script setup lang="ts">
import { computed, ref } from 'vue'
import { Brain, Pencil } from 'lucide-vue-next'
import type { Post } from '../types'
import { memberById } from '../store'
import { toast } from '../toast'
import { cardLine, channelCardNote, editMemory, goneForGood, loadMoves, moveMemory, restoreMemory, undoMemory, MAX_LENGTH, type MemoryCardMeta, type MemoryMove } from '../memory'
import { Button } from '@/components/ui/button'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuLabel, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import { Textarea } from '@/components/ui/textarea'

// A memory an agent saved in this thread (memory, slices 1 and 3; steps 1 and 5 of mockups/cowork/memory.html): where it was kept, what it says
// and how the agent knows it, with Undo, Edit and Move. Everyone in the thread sees it: a project's memory is only saved from a channel everyone in
// the project sees, and a channel's own (a private channel's, a group message's) only to that channel's people. A channel's memory moves only where
// everyone may see the channel, so its project is offered as not allowed; once forgotten, its text is gone for good.
const props = defineProps<{ post: Post }>()
const m = computed(() => (props.post.meta?.memory ?? {}) as MemoryCardMeta)
const agent = computed(() => memberById(props.post.authorId))
const toldBy = computed(() => m.value.toldBy != null ? memberById(m.value.toldBy)?.displayName.split(' ')[0] ?? null : null)
const line = computed(() => cardLine(agent.value?.displayName ?? 'An agent', m.value, toldBy.value))
const channel = computed(() => m.value.layer === 'channel')
const moves = ref<MemoryMove[] | null>(null)
async function openMoves(open: boolean) { if (open && moves.value == null) { try { moves.value = (await loadMoves(m.value.id)).moves } catch { moves.value = [] } } }
const move = (to: MemoryMove) => act(() => moveMemory(m.value.id, to.layer, to.ownerId))
const editing = ref(false), draft = ref(''), busy = ref(false)

async function act(run: () => Promise<unknown>) {
  if (busy.value) return
  busy.value = true
  try { await run(); return true } catch (e) { toast(e instanceof Error ? e.message : 'Try again.'); return false } finally { busy.value = false }
}
const undo = () => act(() => undoMemory(m.value.id))
const bringBack = () => act(() => restoreMemory(m.value.id))
function edit() { draft.value = props.post.body; editing.value = true }
async function save() { if (await act(() => editMemory(m.value.id, draft.value.trim()))) editing.value = false }
</script>
<template>
  <div class="my-1.5 ml-[54px] grid max-w-[560px] grid-cols-[16px_minmax(0,1fr)] gap-2.5 rounded-card border px-3 py-2.5 text-[13px]" :data-post="post.id"
    :class="m.state !== 'kept' && 'opacity-75'"
    style="border-color: color-mix(in srgb, var(--accent) 32%, var(--border)); background: color-mix(in srgb, var(--accent) 6%, var(--card-bg))"
    data-testid="memory-card" :data-state="m.state" :data-memory="m.id">
    <Brain :size="16" class="mt-px text-accent-text" aria-hidden="true" />
    <div class="grid min-w-0 gap-1">
      <div class="flex flex-wrap items-center gap-1.5 text-[12.5px] text-muted" data-testid="memory-card-line">
        <span><template v-if="m.state === 'forgotten'">Undone · </template>{{ line }}</span>
        <span class="rounded-full bg-text/8 px-1.5 text-[11px] text-text" data-testid="memory-kind">{{ m.kind }}</span>
        <span v-if="m.learnedAgain" class="text-[11.5px]">learned again, kept longer</span>
      </div>
      <template v-if="editing">
        <Textarea :model-value="draft" class="min-h-14 text-[13.5px]" :maxlength="MAX_LENGTH" aria-label="The memory" data-testid="memory-card-text-input" @update:model-value="v => draft = String(v)" />
        <div class="flex items-center gap-1.5">
          <Button size="sm" class="h-7 px-2.5 text-xs" :disabled="busy || !draft.trim()" data-testid="memory-card-save" @click="save">Save</Button>
          <Button size="sm" variant="ghost" class="h-7 px-2.5 text-xs" @click="editing = false">Cancel</Button>
          <span class="ml-auto text-[11.5px] text-muted">{{ draft.length }} / {{ MAX_LENGTH }}</span>
        </div>
      </template>
      <div v-else class="text-[13.5px] break-words text-text" :class="m.state !== 'kept' && 'line-through decoration-muted/60'" data-testid="memory-card-text">{{ post.body }}</div>
      <div v-if="m.how" class="text-[12.5px] text-muted" data-testid="memory-card-how">How {{ agent?.displayName ?? 'the agent' }} knows: {{ m.how }}</div>
      <div v-if="channel && m.state === 'kept'" class="text-[12.5px] text-muted" data-testid="memory-card-note">{{ channelCardNote(m.ownerName) }}</div>
      <div v-if="m.state === 'replaced'" class="text-[12.5px] text-muted" data-testid="memory-card-replaced">Replaced by a newer memory.</div>
      <div v-else-if="!editing" class="mt-0.5 flex flex-wrap items-center gap-1.5">
        <template v-if="m.state === 'kept'">
          <Button size="sm" variant="outline" class="h-7 px-2.5 text-xs" :disabled="busy" data-testid="memory-undo" @click="undo">Undo</Button>
          <Button size="sm" variant="ghost" class="h-7 gap-1 px-2 text-xs" :disabled="busy" data-testid="memory-edit" @click="edit"><Pencil :size="12" aria-hidden="true" />Edit</Button>
          <DropdownMenu v-if="channel" @update:open="openMoves">
            <DropdownMenuTrigger as-child><Button size="sm" variant="ghost" class="h-7 px-2 text-xs" :disabled="busy" data-testid="memory-move">Move to…</Button></DropdownMenuTrigger>
            <DropdownMenuContent align="start" class="w-72">
              <DropdownMenuLabel class="text-[12px] font-normal tracking-normal normal-case text-muted">Only where everyone may see {{ m.ownerName?.startsWith('#') ? m.ownerName : 'this group message' }}</DropdownMenuLabel>
              <DropdownMenuItem v-for="to in moves ?? []" :key="to.layer + to.ownerId" :disabled="!to.allowed" :title="to.why ?? undefined" data-testid="memory-move-to" :data-allowed="to.allowed" @select="move(to)">
                <span class="grid gap-0.5"><span>{{ to.name }}</span><span v-if="!to.allowed" class="text-[11.5px] text-muted">not allowed from here</span></span>
              </DropdownMenuItem>
              <DropdownMenuItem v-if="moves && !moves.length" disabled>Nowhere else it may go</DropdownMenuItem>
            </DropdownMenuContent>
          </DropdownMenu>
          <Button v-else size="sm" variant="ghost" class="h-7 px-2 text-xs" disabled title="Moving a memory comes later" data-testid="memory-move">Move to…</Button>
        </template>
        <span v-else-if="goneForGood(m.layer)" class="text-[12.5px] text-muted" data-testid="memory-card-gone">Forgotten for good: its text was deleted.</span>
        <Button v-else size="sm" variant="outline" class="h-7 px-2.5 text-xs" :disabled="busy" data-testid="memory-bring-back" @click="bringBack">Bring it back</Button>
      </div>
    </div>
  </div>
</template>
