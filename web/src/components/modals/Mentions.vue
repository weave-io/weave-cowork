<script setup lang="ts">
import { onMounted, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { AtSign, Check } from 'lucide-vue-next'
import { get } from '../../api'
import { store, closeModal, memberById, loadUnread } from '../../store'
import AppDialog from '../AppDialog.vue'
import MemberAvatar from '../MemberAvatar.vue'
import AgentBadge from '../AgentBadge.vue'
import RequestCard from '../RequestCard.vue'
import type { FixRequest } from '../../refusals'
import { EmptyState } from '@/components/ui/empty-state'
import { RelativeTime } from '@/components/ui/relative-time'

interface Mention { postId: number; channelId: number; channelName: string; threadId: number | null; authorId: number; excerpt: string; at: number; unread: boolean }
const items = ref<Mention[]>([]), requests = ref<FixRequest[]>([]), loaded = ref(false)
// requests done from here stay, saying so, until the dialog closes (the server's list drops them at once)
const done = ref<{ request: FixRequest; text: string }[]>([])
const router = useRouter()
async function load() {
  const [m, r] = await Promise.all([get<Mention[]>('/mentions'), get<FixRequest[]>('/requests')])
  items.value = m; requests.value = r.filter(x => !done.value.some(d => d.request.id === x.id)); loaded.value = true
}
onMounted(load)
watch(() => store.viewsVersion, load)
function go(m: { channelId: number | null; threadId: number | null }) { if (m.channelId == null) return; closeModal(); router.push(m.threadId ? `/c/${m.channelId}/t/${m.threadId}` : `/c/${m.channelId}`) }
function fixed(id: number, text: string) {
  const r = requests.value.find(x => x.id === id)
  if (r) done.value.push({ request: r, text })
  requests.value = requests.value.filter(x => x.id !== id); loadUnread()
}
function dismissed(id: number) { requests.value = requests.value.filter(x => x.id !== id); loadUnread() }
</script>
<template>
  <AppDialog title="Mentions" description="Where someone wrote your @name, and what's waiting for you." wide @close="closeModal">
    <section v-if="requests.length || done.length" class="mb-2" data-testid="needs-you">
      <h3 class="m-0 flex items-center gap-2 px-2 pt-1 pb-1.5 text-[12.5px] font-medium text-muted">Needs you
        <span v-if="requests.length" class="rounded-full bg-text/8 px-1.5 text-[11px]">{{ requests.length }}</span></h3>
      <RequestCard v-for="r in requests" :key="r.id" :request="r" @done="fixed" @dismissed="dismissed" @open="go" />
      <div v-for="d in done" :key="d.request.id" class="mb-2 grid gap-1 rounded-card border border-border px-3 py-2.5" data-testid="request-done">
        <div class="flex items-center gap-2 text-[13px]"><MemberAvatar :member="memberById(d.request.askerId)" size="sm" /><b class="font-semibold">{{ memberById(d.request.askerId)?.displayName }}</b>
          <span v-if="d.request.channelName" class="text-muted">in #{{ d.request.channelName }}</span></div>
        <div class="flex items-center gap-1.5 text-[13px] text-running-text"><Check :size="14" aria-hidden="true" />Done<span class="text-muted">· {{ d.text }}</span></div>
      </div>
    </section>
    <h3 v-if="(requests.length || done.length) && items.length" class="m-0 px-2 pt-1 pb-1 text-[12.5px] font-medium text-muted">Mentions</h3>
    <EmptyState v-if="loaded && !items.length && !requests.length && !done.length" :icon="AtSign" title="No mentions yet" description="When someone writes @you in a channel or a thread, it shows up here." />
    <ul v-else class="m-0 list-none p-0" data-testid="mentions-list">
      <li v-for="m in items" :key="m.postId">
        <button type="button" class="flex w-full items-start gap-2.5 rounded-btn border-0 bg-transparent px-2 py-2 text-left text-text transition-colors hover:bg-text/5" :data-unread="m.unread" data-testid="mention" @click="go(m)">
          <MemberAvatar :member="memberById(m.authorId)" size="sm" />
          <span class="min-w-0 flex-1">
            <span class="flex items-center gap-1.5 text-[13px]"><b class="font-semibold">{{ memberById(m.authorId)?.displayName }}</b><AgentBadge v-if="memberById(m.authorId)?.kind === 'agent'" />
              <span class="text-muted">in #{{ m.channelName }}{{ m.threadId ? ' · thread' : '' }}</span><span class="ml-auto shrink-0 text-xs text-muted"><RelativeTime :at="m.at" compact /></span></span>
            <span class="mt-0.5 block text-[13.5px] break-words" :class="m.unread ? 'text-text' : 'text-muted'">{{ m.excerpt }}</span>
          </span>
          <i v-if="m.unread" class="mt-1.5 size-2 shrink-0 rounded-full bg-accent" aria-label="Unread" />
        </button>
      </li>
    </ul>
  </AppDialog>
</template>
