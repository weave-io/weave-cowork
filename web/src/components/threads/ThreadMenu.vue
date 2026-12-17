<script setup lang="ts">
import { computed } from 'vue'
import { Ellipsis, Pencil, Link, FilePlus, MessageSquareLock, Ghost, Brain } from 'lucide-vue-next'
import { documentDialog } from '../../documents'
import { memberById, store } from '../../store'
import { threadPath } from '../../threads'
import type { ThreadState } from '../../types'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuLabel, DropdownMenuSeparator, DropdownMenuSub, DropdownMenuSubContent, DropdownMenuSubTrigger, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import TalkPrivatelyPicker from './TalkPrivatelyPicker.vue'
import { usage } from './session'
import { setOffTheRecord } from '../../memory'
import { toast } from '../../toast'

// A thread's ⋯ in its header: rename it, copy a link to it, open a document in it (writing together), talk privately with an agent about it (side
// conversations; not in a direct message), take it off the record or back on (memory, slice 3: whoever started it or a lead), and who started it
// and what it has used (what the header's second line said).
const props = defineProps<{ thread: ThreadState; channelId: number }>()
const emit = defineEmits<{ rename: [] }>()
const starter = computed(() => memberById(props.thread.startedBy ?? 0))
const used = computed(() => usage(props.thread.agents))
const direct = computed(() => store.channels.find(c => c.id === props.channelId)?.kind === 'direct')
const canRename = computed(() => props.thread.canRename !== false && !!props.thread.summary)
const offTheRecord = computed(() => !!props.thread.summary?.offTheRecord)
const canGoOff = computed(() => !!props.thread.canGoOffTheRecord && !!props.thread.summary && !props.thread.summary.archived)
async function toggleRecord() {
  try {
    const s = await setOffTheRecord(props.thread.rootId, !offTheRecord.value)
    if (store.feed.thread?.rootId === props.thread.rootId) store.feed.thread.summary = { ...s, unread: store.feed.thread.summary?.unread ?? 0 }
  } catch (e) { toast(e instanceof Error ? e.message : 'Try again.') }
}
let renaming = false
const copyLink = () => navigator.clipboard?.writeText(location.origin + threadPath(props.channelId, props.thread.rootId)).catch(() => {})
// the title's editor takes the focus: the closing menu mustn't hand it back to ⋯
function closed(e: Event) { if (renaming) { e.preventDefault(); renaming = false; emit('rename') } }
</script>
<template>
  <DropdownMenu>
    <DropdownMenuTrigger as-child>
      <button type="button" class="grid size-7 shrink-0 cursor-pointer place-items-center rounded-btn border-0 bg-transparent text-muted transition-colors hover:bg-text/6 hover:text-text data-[state=open]:bg-text/6 data-[state=open]:text-text"
        aria-label="More" title="More" data-testid="thread-more"><Ellipsis :size="16" /></button>
    </DropdownMenuTrigger>
    <DropdownMenuContent align="end" class="w-60" @close-auto-focus="closed">
      <DropdownMenuItem v-if="canRename" data-testid="rename-thread" @select="renaming = true"><Pencil />Rename thread</DropdownMenuItem>
      <DropdownMenuItem data-testid="copy-thread-link" @select="copyLink"><Link />Copy link to thread</DropdownMenuItem>
      <DropdownMenuItem data-testid="open-a-document" @select="documentDialog.threadId = thread.rootId"><FilePlus />Open a document or a whiteboard…</DropdownMenuItem>
      <DropdownMenuSub v-if="!direct">
        <DropdownMenuSubTrigger data-testid="thread-talk-privately"><MessageSquareLock />Talk privately</DropdownMenuSubTrigger>
        <DropdownMenuSubContent class="w-[290px]">
          <TalkPrivatelyPicker :about="{ threadId: thread.rootId, postId: null, channelId }" label="this thread" />
        </DropdownMenuSubContent>
      </DropdownMenuSub>
      <DropdownMenuItem v-if="canGoOff" data-testid="thread-off-the-record" @select="toggleRecord">
        <template v-if="offTheRecord"><Brain />Turn memory back on</template><template v-else><Ghost />Go off the record</template>
      </DropdownMenuItem>
      <template v-if="starter || used">
        <DropdownMenuSeparator />
        <DropdownMenuLabel v-if="starter" class="text-[12.5px] font-normal tracking-normal normal-case text-muted" data-testid="thread-started-by">Started by {{ starter.displayName }}</DropdownMenuLabel>
        <DropdownMenuLabel v-if="used" class="text-[12.5px] font-normal tracking-normal normal-case text-muted" data-testid="thread-usage">Used {{ used }}</DropdownMenuLabel>
      </template>
    </DropdownMenuContent>
  </DropdownMenu>
</template>
