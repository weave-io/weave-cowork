<script setup lang="ts">
import { computed, ref } from 'vue'
import { useRouter } from 'vue-router'
import { Lock } from 'lucide-vue-next'
import { authorById, closeModal, memberById, store } from '../../store'
import { talkPrivately, type SideAbout } from '../../sideConversations'
import { threadPath } from '../../threads'
import { newClientId } from '../../sending'
import { Button } from '@/components/ui/button'
import { Textarea } from '@/components/ui/textarea'
import { ErrorNote } from '@/components/ui/error-note'
import AppDialog from '../AppDialog.vue'

// Talk privately (side conversations, slice 1): what the person writes to the agent they picked, about the thread (and the post they pointed at).
// Sending it starts the side conversation: their direct message with the agent gets it, and its thread there opens. Nothing is posted in the
// thread it's about. (Slice 3 moves this beside the thread.)
const props = defineProps<{ about: SideAbout; label: string; agentId: number; projectId: number | null }>()
const router = useRouter()
const agent = computed(() => memberById(props.agentId))
const text = ref(''), busy = ref(false), error = ref('')
const clientId = newClientId()
const thread = computed(() => store.feed.thread?.rootId === props.about.threadId ? store.feed.thread : null)
const threadTitle = computed(() => thread.value?.summary?.title ?? excerpt(thread.value?.root.body ?? store.feed.posts.find(p => p.id === props.about.threadId)?.body ?? 'this thread', 60))
const channelName = computed(() => store.channels.find(c => c.id === props.about.channelId)?.name ?? '')
// the post they pointed at, as the thread shows it: who wrote it and how it starts
const pointed = computed(() => {
  if (props.about.postId == null) return null
  const p = [thread.value?.root, ...(thread.value?.replies ?? []), ...store.feed.posts].find(x => x?.id === props.about.postId)
  return p ? { who: authorById(p.authorId)?.displayName ?? 'Someone', text: excerpt(p.body, 160) } : null
})
function excerpt(s: string, n: number) { const one = s.replace(/\s+/g, ' ').trim(); return one.length > n ? one.slice(0, n - 1).trimEnd() + '…' : one }

async function send() {
  if (!text.value.trim() || busy.value) return
  busy.value = true; error.value = ''
  try {
    const r = await talkPrivately(props.about, props.agentId, text.value.trim(), props.projectId, clientId)
    for (let i = 0; i < 40 && !store.channels.some(c => c.id === r.channelId); i++) await new Promise(res => setTimeout(res, 50))
    closeModal(); router.push(threadPath(r.channelId, r.threadId))
  } catch (e: any) { error.value = e?.message ?? "Couldn't send it. Try again." }
  finally { busy.value = false }
}
const keys = (e: KeyboardEvent) => { if (e.key === 'Enter' && (e.metaKey || e.ctrlKey)) { e.preventDefault(); send() } }
</script>
<template>
  <AppDialog :title="`Talk privately with ${agent?.handle ?? 'the agent'}`" @close="closeModal">
    <div class="grid gap-3" data-testid="talk-privately">
      <div class="grid gap-1 rounded-card border border-border bg-text/3 px-3 py-2 text-[12.5px]" data-testid="talk-privately-about">
        <span class="flex min-w-0 items-center gap-1.5 text-muted"><Lock :size="12" aria-hidden="true" class="shrink-0" />
          <span class="min-w-0 truncate">About <b class="font-medium text-text">{{ label }}</b> in “{{ threadTitle }}” · #{{ channelName }}</span></span>
        <span v-if="pointed" class="line-clamp-2 text-muted"><b class="font-medium text-text">{{ pointed.who }}:</b> {{ pointed.text }}</span>
      </div>
      <Textarea v-model="text" :placeholder="`Message ${agent?.handle ?? 'the agent'} privately…`" :aria-label="`Message ${agent?.handle ?? 'the agent'} privately`"
        class="min-h-24 text-[13.5px]" autofocus data-testid="talk-privately-text" @keydown="keys" />
      <p class="m-0 flex items-start gap-1.5 text-[12.5px] text-muted"><Lock :size="12" aria-hidden="true" class="mt-0.5 shrink-0" />
        <span>Only you and {{ agent?.handle ?? 'the agent' }} see this. Nobody in the thread is told. It opens in your direct message with {{ agent?.handle ?? 'it' }}.</span></p>
      <ErrorNote v-if="error" :message="error" compact />
    </div>
    <template #footer>
      <Button variant="ghost" @click="closeModal">Cancel</Button>
      <Button :disabled="!text.trim() || busy" data-testid="talk-privately-send" @click="send">Send</Button>
    </template>
  </AppDialog>
</template>
