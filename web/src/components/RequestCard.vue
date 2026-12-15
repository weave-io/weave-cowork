<script setup lang="ts">
import { computed, ref } from 'vue'
import { Check } from 'lucide-vue-next'
import { api, post } from '../api'
import { memberById, channelLabel } from '../store'
import { fix, headline, why, type FixRequest } from '../refusals'
import { Button } from '@/components/ui/button'
import { RelativeTime } from '@/components/ui/relative-time'
import MemberAvatar from './MemberAvatar.vue'

// A request in the inbox: someone mentioned an agent that couldn't take it, and this person can change that with one button, which runs the
// command its settings screen runs (decided 12 December 2026). "Not now" puts it off for this person only.
const props = defineProps<{ request: FixRequest }>()
const emit = defineEmits<{ done: [id: number, text: string]; dismissed: [id: number]; open: [r: FixRequest] }>()
const asker = computed(() => memberById(props.request.askerId))
const agent = computed(() => memberById(props.request.agentId)?.handle ?? 'the agent')
const action = computed(() => fix(props.request, asker.value?.displayName ?? 'Someone', agent.value))
const busy = ref(false), error = ref('')
async function press() {
  busy.value = true; error.value = ''
  try { await api(action.value.method, action.value.path, action.value.body); emit('done', props.request.id, action.value.done) }
  catch (e: any) { error.value = e?.message ?? 'That didn\'t work. Try again.' }
  finally { busy.value = false }
}
async function notNow() {
  emit('dismissed', props.request.id)
  await post(`/requests/${props.request.id}/dismiss`).catch(() => {})
}
</script>

<template>
  <div class="request mb-2 grid gap-1.5 rounded-card border px-3 py-2.5" :data-reason="request.reason" data-testid="request">
    <div class="flex items-center gap-2 text-[13px]">
      <MemberAvatar :member="asker" size="sm" /><b class="font-semibold">{{ asker?.displayName }}</b>
      <span v-if="request.channelName" class="truncate text-muted">in {{ channelLabel(request.channelId, request.channelName) }}</span>
      <span class="ml-auto shrink-0 text-xs text-muted"><RelativeTime :at="request.at" compact /></span>
    </div>
    <div class="text-[13.5px]" data-testid="request-headline">{{ headline(request, asker?.displayName ?? 'Someone', agent) }}</div>
    <div v-if="request.excerpt" class="border-0 border-l-2 border-solid border-border-strong pl-2.5 text-[13px] text-muted break-words">{{ request.excerpt }}</div>
    <div class="text-[12.5px] text-muted" data-testid="request-why">{{ why(request, asker?.displayName ?? 'Someone', agent) }}</div>
    <div class="mt-0.5 flex flex-wrap items-center gap-1.5">
      <Button size="sm" :disabled="busy" data-testid="request-fix" @click="press">{{ action.label }}</Button>
      <Button size="sm" variant="ghost" class="text-muted" data-testid="request-not-now" @click="notNow">Not now</Button>
      <Button v-if="request.postId" size="sm" variant="ghost" class="text-muted" data-testid="request-open" @click="emit('open', request)">Open the post</Button>
    </div>
    <div v-if="error" class="text-[12.5px] text-error-text" role="alert">{{ error }}</div>
  </div>
</template>

<style scoped>
.request { border-color: color-mix(in srgb, var(--idle) 40%, var(--border)); background: color-mix(in srgb, var(--idle) 6%, transparent); }
</style>
