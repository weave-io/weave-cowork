<script setup lang="ts">
import { computed } from 'vue'
import { useRouter } from 'vue-router'
import { Check, Copy, Pencil } from 'lucide-vue-next'
import { Button } from '@/components/ui/button'
import { drafts, putInReplyBox, type ReplyDraft } from '../../sideConversations'
import { threadPath } from '../../threads'
import { toast } from '../../toast'

// A draft reply (side conversations, slice 5): what the agent wrote, in a side conversation, for this person's reply box in the thread it's
// about. Only they see it. "Put it in my reply box" opens that thread with the text in its reply box; they send it, as themselves.
const props = defineProps<{ draft: ReplyDraft }>()
const router = useRouter()
const state = computed(() => drafts.placed[props.draft.id] ?? null)

function place() {
  const d = props.draft
  if (!d.canReply || d.channelId == null) return
  putInReplyBox(d)
  router.push(threadPath(d.channelId, d.threadId))
}
async function copy() {
  try { await navigator.clipboard.writeText(props.draft.text); toast('Copied') } catch { toast("Couldn't copy it here. Select the text instead.") }
}
</script>
<template>
  <div class="my-1 ml-[54px] grid max-w-[520px] gap-2 rounded-card border border-border-strong bg-card-bg px-3 py-2.5" data-testid="draft-reply" :data-draft="draft.id">
    <div class="flex items-start gap-1.5 text-[12.5px] text-muted">
      <Pencil :size="12" class="mt-[3px] shrink-0" aria-hidden="true" />
      <span v-if="draft.threadTitle" class="min-w-0 flex-1">Draft reply for <b class="font-medium text-text">{{ draft.threadTitle }}</b> in #{{ draft.channel }}</span>
      <span v-else class="min-w-0 flex-1">Draft reply</span>
    </div>
    <div class="whitespace-pre-wrap break-words rounded-[8px] bg-text/5 px-2.5 py-1.5 text-[13.5px] text-text" data-testid="draft-reply-text">{{ draft.text }}</div>
    <div class="flex flex-wrap items-center gap-1.5">
      <span v-if="state" class="inline-flex items-center gap-1.5 text-[12.5px] text-running-text" data-testid="draft-reply-placed"><Check :size="12" aria-hidden="true" />In your reply box{{ state === 'sent' ? ' · sent' : '' }}</span>
      <template v-else>
        <Button v-if="draft.canReply" size="sm" data-testid="draft-reply-place" @click="place">Put it in my reply box</Button>
        <span v-else class="text-[12.5px] text-muted">You can't reply in that thread any more.</span>
        <Button size="sm" variant="ghost" data-testid="draft-reply-copy" @click="copy"><Copy :size="13" aria-hidden="true" />Copy</Button>
      </template>
    </div>
  </div>
</template>
