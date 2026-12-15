<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { ArrowUp, Clock } from 'lucide-vue-next'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuLabel, DropdownMenuSeparator, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import { later, schedule, sendLaterPresets, dueLabel } from '../later'
import { toast } from '../toast'
import { useRouter } from 'vue-router'
import { store, channelMembers, currentChannel } from '../store'
import { Button } from '@/components/ui/button'
import AgentBadge from './AgentBadge.vue'
import { sending } from '../sending'

// channelId and threadId say which conversation this composer writes to: a message that didn't send comes back here to edit
const props = defineProps<{ placeholder: string; busy?: boolean; channelId?: number | null; threadId?: number | null }>()
const emit = defineEmits<{ send: [text: string] }>()
const text = ref('')
const el = ref<HTMLTextAreaElement | null>(null)
const pick = ref(0)

const query = computed(() => /(?:^|\s)@([a-zA-Z0-9_-]*)$/.exec(text.value.slice(0, el.value?.selectionStart ?? text.value.length))?.[1] ?? null)
const options = computed(() => {
  if (query.value === null) return []
  const q = query.value.toLowerCase()
  return channelMembers(currentChannel.value).filter(m => m.id !== store.meId && m.handle.toLowerCase().startsWith(q)).slice(0, 5)
})

// "Edit" on a message the server refused: its text comes back to this conversation's composer (what was being typed stays after it)
watch(() => sending.edit, e => {
  if (!e || e.channelId !== props.channelId || e.threadId !== (props.threadId ?? null)) return
  text.value = text.value.trim() ? `${e.body}\n${text.value}` : e.body
  sending.edit = null
  requestAnimationFrame(() => { el.value?.focus(); el.value?.setSelectionRange(e.body.length, e.body.length) })
}, { immediate: true })

function insert(handle: string) {
  const pos = el.value?.selectionStart ?? text.value.length
  const before = text.value.slice(0, pos).replace(/@[a-zA-Z0-9_-]*$/, `@${handle} `)
  text.value = before + text.value.slice(pos)
  pick.value = 0
  requestAnimationFrame(() => { el.value?.focus(); el.value?.setSelectionRange(before.length, before.length) })
}
function onKey(e: KeyboardEvent) {
  if (options.value.length && (e.key === 'Enter' || e.key === 'Tab')) { e.preventDefault(); insert(options.value[pick.value]?.handle ?? options.value[0].handle); return }
  if (options.value.length && e.key === 'ArrowDown') { e.preventDefault(); pick.value = (pick.value + 1) % options.value.length; return }
  if (options.value.length && e.key === 'ArrowUp') { e.preventDefault(); pick.value = (pick.value + options.value.length - 1) % options.value.length; return }
  if (e.key === 'Enter' && !e.shiftKey && !e.isComposing) { e.preventDefault(); send() }
}
function send() {
  const t = text.value.trim()
  if (!t) return
  emit('send', t); text.value = ''
}
// Send later (slice 8): a mention in it gives the work when it's sent; only you see it until then
const router = useRouter()
const custom = ref('')
const laterTimes = computed(() => sendLaterPresets(new Date()))
const waitingHere = computed(() => later.scheduled.filter(s => s.state === 'waiting' && s.channelId === props.channelId && (s.threadId ?? null) === (props.threadId ?? null)))
async function sendLater(at: number) {
  const t = text.value.trim()
  if (!t || props.channelId == null) return
  try { await schedule(props.channelId, props.threadId ?? null, t, at); text.value = ''; toast(`Scheduled for ${dueLabel(at, new Date())}. Only you see it until then.`) }
  catch (e: any) { toast(e?.message ?? "Couldn't schedule it. Try again.") }
}
const sendAtCustom = () => { const at = new Date(custom.value).getTime(); if (at > Date.now()) sendLater(at) }
</script>
<template>
  <div class="relative mx-3 mt-1.5 mb-3">
    <ul v-if="options.length" class="absolute bottom-full left-0 z-10 m-0 mb-1 min-w-[220px] list-none rounded-card border border-border bg-card-bg p-[5px] shadow-(--menu-shadow)" data-testid="mention-list">
      <li v-for="(m, i) in options" :key="m.id" class="flex cursor-pointer items-center gap-2 rounded-[6px] px-2 py-1 text-[13px]" :class="i === pick && 'bg-text/7'" @mousedown.prevent="insert(m.handle)">
        <b>@{{ m.handle }}</b><span class="text-muted">{{ m.displayName }}</span><AgentBadge v-if="m.kind === 'agent'" class="ml-auto" />
      </li>
    </ul>
    <div v-if="waitingHere.length" class="flex items-center gap-1.5 px-2 pb-1.5 text-[12.5px] text-muted" data-testid="scheduled-here">
      <Clock :size="13" aria-hidden="true" />{{ waitingHere.length === 1 ? `1 message scheduled here for ${dueLabel(waitingHere[0].sendAt, new Date())}` : `${waitingHere.length} messages scheduled here` }}
      <button type="button" class="cursor-pointer border-0 bg-transparent p-0 text-[12.5px] font-medium text-accent-text" @click="router.push('/later?tab=scheduled')">See {{ waitingHere.length === 1 ? 'it' : 'them' }}</button>
    </div>
    <!-- the refresh's slim composer: a 44px pill that grows as you type, a neutral border tinted only while you type in it, a round send -->
    <div class="flex min-h-11 items-end gap-2 rounded-composer border border-border-strong bg-card-bg py-[7px] pr-2 pl-4 transition-colors focus-within:border-accent/60" data-testid="composer-box">
      <textarea ref="el" v-model="text" rows="1" :placeholder="placeholder" aria-label="Message" data-testid="composer"
        class="max-h-40 min-h-[24px] flex-1 resize-none border-0 bg-transparent py-[3px] text-sm text-text outline-none placeholder:text-muted" style="field-sizing: content" @keydown="onKey" />
      <DropdownMenu v-if="channelId != null">
        <DropdownMenuTrigger as-child>
          <Button variant="toolbar-icon" size="icon-sm" class="size-7 rounded-full" :disabled="!text.trim()" aria-label="Send later" title="Send later" data-testid="send-later"><Clock :size="14" /></Button>
        </DropdownMenuTrigger>
        <DropdownMenuContent align="end" class="w-[260px]" data-testid="send-later-menu">
          <DropdownMenuLabel class="text-[12px] font-normal text-muted">Send later</DropdownMenuLabel>
          <DropdownMenuItem v-for="t in laterTimes" :key="t.label" :data-when="t.label" @select="sendLater(t.at)">{{ t.label }}<span class="ml-auto text-[12px] text-muted">{{ new Date(t.at).toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' }) }}</span></DropdownMenuItem>
          <DropdownMenuSeparator />
          <div class="flex items-center gap-1.5 px-2 py-1.5" @keydown.stop>
            <input v-model="custom" type="datetime-local" aria-label="Pick a time" class="h-8 min-w-0 flex-1 rounded-btn border border-input bg-card-bg px-2 text-[12.5px] text-text" data-testid="send-later-custom" />
            <Button size="sm" variant="outline" class="h-8" :disabled="!custom" @click="sendAtCustom">Set</Button>
          </div>
          <p class="m-0 px-2 pb-1.5 text-[12px] text-muted">A mention in it gives the work when it's sent. If the agent can't take it then, only you're told.</p>
        </DropdownMenuContent>
      </DropdownMenu>
      <Button size="icon-sm" class="size-7 rounded-full" :disabled="!text.trim()" aria-label="Send" @click="send"><ArrowUp :size="15" /></Button>
    </div>
    <slot name="under" />
  </div>
</template>
