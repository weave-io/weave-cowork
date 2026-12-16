<script setup lang="ts">
import { computed, ref } from 'vue'
import { useRouter } from 'vue-router'
import { Archive, GitBranch } from 'lucide-vue-next'
import { ApiError, post } from '../../api'
import { closeModal, store } from '../../store'
import { threadPath } from '../../threads'
import { discard, newClientId, sending } from '../../sending'
import type { Post } from '../../types'
import { Button } from '@/components/ui/button'
import { Textarea } from '@/components/ui/textarea'
import { ErrorNote } from '@/components/ui/error-note'
import { Spinner } from '@/components/ui/spinner'
import AppDialog from '../AppDialog.vue'

// Continue in a new thread (thread archive, mockups/cowork/thread-lifecycle.html, proposal B step 6): nobody posts in an archived thread, so
// what someone has to add starts a new thread in the same channel that links back and quotes its outcome. A message the archived thread refused
// is what they start with. Mentions give agents the work as usual; sending it lands them in the new thread.
const props = defineProps<{ threadId: number; channelId: number; title: string; outcome?: string | null; branch?: string | null }>()
const router = useRouter()
const refused = computed(() => sending.messages.find(m => m.threadId === props.threadId && m.state === 'refused') ?? null)
const text = ref(refused.value?.body ?? ''), busy = ref(false), error = ref('')
const clientId = newClientId()
const channelName = computed(() => store.channels.find(c => c.id === props.channelId)?.name ?? '')

async function send() {
  if (!text.value.trim() || busy.value) return
  busy.value = true; error.value = ''
  try {
    const p: Post = await post(`/threads/${props.threadId}/continue`, { body: text.value.trim(), clientId })
    if (refused.value) discard(refused.value.clientId)
    closeModal(); router.push(threadPath(p.channelId, p.id))
  } catch (e) { error.value = e instanceof ApiError ? e.message : 'It wasn’t sent. Try again.' }
  finally { busy.value = false }
}
const keys = (e: KeyboardEvent) => { if (e.key === 'Enter' && (e.metaKey || e.ctrlKey)) { e.preventDefault(); send() } }
</script>
<template>
  <AppDialog title="Continue in a new thread" @close="closeModal">
    <div class="grid gap-3" data-testid="continue-thread">
      <div class="grid gap-1 rounded-card border border-border bg-text/3 px-3 py-2 text-[12.5px]" data-testid="continue-thread-quote">
        <span class="flex min-w-0 items-center gap-1.5"><Archive :size="12" aria-hidden="true" class="shrink-0 text-muted" />
          <span class="min-w-0 truncate">Continues <b class="font-medium">“{{ title }}”</b></span><span class="status-pill archived shrink-0">archived</span></span>
        <span v-if="outcome" class="line-clamp-2 text-muted">Outcome: {{ outcome }}</span>
        <span v-if="branch" class="flex min-w-0 items-center gap-1.5 text-muted"><GitBranch :size="12" aria-hidden="true" class="shrink-0" /><code class="min-w-0 truncate">{{ branch }}</code></span>
      </div>
      <Textarea v-model="text" :placeholder="`Message #${channelName}…`" :aria-label="`Message #${channelName}`"
        class="min-h-24 text-[13.5px]" autofocus data-testid="continue-thread-text" @keydown="keys" />
      <p class="m-0 text-[12.5px] text-muted">It starts a new thread in #{{ channelName }} that links back here and quotes the outcome. Mention an agent to give it the work: it starts afresh{{ branch ? ' on the same branch' : '' }} and can read this thread.</p>
      <ErrorNote v-if="error" :message="error" compact data-testid="continue-thread-error" />
    </div>
    <template #footer>
      <Button variant="ghost" :disabled="busy" @click="closeModal">Cancel</Button>
      <Button :disabled="!text.trim() || busy" :aria-busy="busy || undefined" data-testid="continue-thread-send" @click="send"><Spinner v-if="busy" size="sm" />{{ busy ? 'Starting…' : 'Start thread' }}</Button>
    </template>
  </AppDialog>
</template>
