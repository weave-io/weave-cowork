<script setup lang="ts">
import { ref } from 'vue'
import { toast } from '../../toast'
import { loadMoves, moveLabel, movedLine, moveMemory, type MemoryMove } from '../../memory'
import { Button } from '@/components/ui/button'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuLabel, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'

// Move to… (memory, slices 3 and 4): where a memory may go, from the server's rule that everyone who may see the target must see where it was
// learned. A channel's memory is offered its project (not allowed unless everyone there sees the channel); yours, the project it was learned in
// and Lumen Labs'; a project's, Lumen Labs'. Into Lumen Labs' memory anyone but an admin only suggests it, and it waits for an admin.
const props = defineProps<{ memoryId: string; note?: string; size?: 'card' | 'row' }>()
const emit = defineEmits<{ moved: [to: MemoryMove] }>()
const moves = ref<MemoryMove[] | null>(null), busy = ref(false)
async function open(isOpen: boolean) { if (isOpen && moves.value == null) { try { moves.value = (await loadMoves(props.memoryId)).moves } catch { moves.value = [] } } }
async function move(to: MemoryMove) {
  if (busy.value) return
  busy.value = true
  try { await moveMemory(props.memoryId, to.layer, to.ownerId); toast(movedLine(to)); moves.value = null; emit('moved', to) }
  catch (e) { toast(e instanceof Error ? e.message : 'Try again.') } finally { busy.value = false }
}
</script>
<template>
  <DropdownMenu @update:open="open">
    <DropdownMenuTrigger as-child>
      <Button size="sm" variant="ghost" :class="size === 'row' ? 'h-7 px-2 text-xs' : 'h-7 px-2 text-xs'" :disabled="busy" data-testid="memory-move">Move to…</Button>
    </DropdownMenuTrigger>
    <DropdownMenuContent align="start" class="w-72">
      <DropdownMenuLabel v-if="note" class="text-[12px] font-normal tracking-normal normal-case text-muted">{{ note }}</DropdownMenuLabel>
      <DropdownMenuItem v-for="to in moves ?? []" :key="to.layer + to.ownerId" :disabled="!to.allowed" :title="to.why ?? undefined" data-testid="memory-move-to"
        :data-allowed="to.allowed" :data-layer="to.layer" @select="move(to)">
        <span class="grid gap-0.5"><span>{{ moveLabel(to) }}</span><span v-if="!to.allowed" class="text-[11.5px] text-muted">not allowed from here</span></span>
      </DropdownMenuItem>
      <DropdownMenuItem v-if="moves && !moves.length" disabled>Nowhere else it may go</DropdownMenuItem>
    </DropdownMenuContent>
  </DropdownMenu>
</template>
