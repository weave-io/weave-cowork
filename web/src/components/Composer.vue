<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { ClipboardList } from 'lucide-vue-next'
import FormDialog from './automations/FormDialog.vue'
import type { AutomationAuthor } from '../automations'
import { ArrowUp, Clock, Plus, FileText, X, Bold, Italic, Strikethrough, Code, SquareCode, Link, List, Type, Pencil } from 'lucide-vue-next'
import { upload } from '../api'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuLabel, DropdownMenuSeparator, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import { later, schedule, sendLaterPresets, dueLabel } from '../later'
import { toast } from '../toast'
import { useRouter } from 'vue-router'
import { store, channelMembers, currentChannel, memberById } from '../store'
import { Button } from '@/components/ui/button'
import AgentBadge from './AgentBadge.vue'
import { sending } from '../sending'
import { drafts, withDraft } from '../sideConversations'

// channelId and threadId say which conversation this composer writes to: a message that didn't send comes back here to edit
// tone 'private': a side conversation's reply box, its border in the private line (side conversations, slice 3); its #top slot holds the about chip
// #under gets what's typed and giveTo(handle), for the line that says who gets it
const props = defineProps<{ placeholder: string; busy?: boolean; channelId?: number | null; threadId?: number | null; tone?: 'private' }>()
const emit = defineEmits<{ send: [text: string, fileIds: string[]] }>()
const text = ref('')
// the forms in this channel (a top-level composer only): each an automation that's on, whose trigger is a form here
const forms = computed(() => props.threadId == null ? store.automations.filter(a => a.state === 'on' && a.form && a.channelId === props.channelId) : [])
const filling = ref<AutomationAuthor | null>(null)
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

// "Put it in my reply box" on a draft reply (side conversations, slice 5): the draft comes to this thread's reply box. It replaces only an
// empty box or the draft put here last, untouched; anything typed stays, under it. Once sent it's an ordinary post, with no mark.
const drafted = ref<{ draftId: string; agentId: number; text: string } | null>(null)
watch(() => drafts.toPlace, d => {
  if (!d || props.threadId == null || d.channelId !== props.channelId || d.threadId !== props.threadId) return
  text.value = withDraft(text.value, drafted.value?.text ?? null, d.text)
  drafted.value = { draftId: d.draftId, agentId: d.agentId, text: d.text }
  drafts.toPlace = null
  requestAnimationFrame(() => { el.value?.focus(); el.value?.setSelectionRange(text.value.length, text.value.length) })
}, { immediate: true })
const draftedWith = computed(() => drafted.value && text.value.trim() ? memberById(drafted.value.agentId)?.displayName ?? 'an agent' : null)

function insert(handle: string) {
  const pos = el.value?.selectionStart ?? text.value.length
  const before = text.value.slice(0, pos).replace(/@[a-zA-Z0-9_-]*$/, `@${handle} `)
  text.value = before + text.value.slice(pos)
  pick.value = 0
  requestAnimationFrame(() => { el.value?.focus(); el.value?.setSelectionRange(before.length, before.length) })
}
// a name pressed under a thread's reply box (WhoGetsThis): the mention goes first, what's typed stays after it
function giveTo(handle: string) {
  text.value = `@${handle} ${text.value}`
  requestAnimationFrame(() => { el.value?.focus(); el.value?.setSelectionRange(text.value.length, text.value.length) })
}
function onKey(e: KeyboardEvent) {
  if (options.value.length && (e.key === 'Enter' || e.key === 'Tab')) { e.preventDefault(); insert(options.value[pick.value]?.handle ?? options.value[0].handle); return }
  if (options.value.length && e.key === 'ArrowDown') { e.preventDefault(); pick.value = (pick.value + 1) % options.value.length; return }
  if (options.value.length && e.key === 'ArrowUp') { e.preventDefault(); pick.value = (pick.value + options.value.length - 1) % options.value.length; return }
  if (e.key === 'Enter' && !e.shiftKey && !e.isComposing) { e.preventDefault(); send() }
  if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'b') { e.preventDefault(); wrap('**') }
  if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'i') { e.preventDefault(); wrap('_') }
}
function send() {
  const t = text.value.trim()
  if (!t && !files.value.length) return
  if (files.value.some(f => !f.id)) return                 // still uploading
  emit('send', t, files.value.map(f => f.id!)); text.value = ''; files.value = []
  if (drafted.value) { drafts.placed[drafted.value.draftId] = 'sent'; drafted.value = null }
}
// files (slice 10): uploaded into the channel as they're picked, sent with the message; an agent it goes to gets them in its workspace
const files = ref<{ key: string; name: string; size: number; id: string | null; error: string | null }[]>([])
const picker = ref<HTMLInputElement | null>(null)
const sizeOf = (n: number) => n < 1024 ? `${n} B` : n < 1024 * 1024 ? `${Math.round(n / 1024)} KB` : `${(n / 1024 / 1024).toFixed(1)} MB`
async function pickFiles(e: Event) {
  const list = Array.from((e.target as HTMLInputElement).files ?? []); (e.target as HTMLInputElement).value = ''
  for (const f of list) {
    const row = { key: Math.random().toString(36).slice(2), name: f.name, size: f.size, id: null as string | null, error: null as string | null }
    files.value = [...files.value, row]
    try { const r = await upload<{ id: string }>(`/channels/${props.channelId}/files`, f, f.name); files.value = files.value.map(x => x.key === row.key ? { ...x, id: r.id } : x) }
    catch (err: any) { files.value = files.value.map(x => x.key === row.key ? { ...x, error: err?.message ?? "Couldn't upload it." } : x) }
  }
}
const dropFile = (key: string) => { files.value = files.value.filter(f => f.key !== key) }
const ready = computed(() => (text.value.trim() || files.value.length) && files.value.every(f => f.id))
// formatting (slice 10): markdown around what's selected, from a row of buttons the Aa button shows
const formatting = ref(false)
function wrap(before: string, after = before, block = false) {
  const t = el.value; if (!t) return
  const [a, b] = [t.selectionStart, t.selectionEnd]
  const picked = text.value.slice(a, b) || (block ? 'code' : 'text')
  const open = block && a > 0 && text.value[a - 1] !== '\n' ? '\n' + before : before
  text.value = text.value.slice(0, a) + open + picked + after + text.value.slice(b)
  requestAnimationFrame(() => { t.focus(); t.setSelectionRange(a + open.length, a + open.length + picked.length) })
}
function listLine() {
  const t = el.value; if (!t) return
  const a = t.selectionStart, start = text.value.lastIndexOf('\n', a - 1) + 1
  text.value = text.value.slice(0, start) + '- ' + text.value.slice(start)
  requestAnimationFrame(() => { t.focus(); t.setSelectionRange(a + 2, a + 2) })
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
        <b>@{{ m.handle }}</b><span class="text-muted">{{ m.displayName }}</span><span v-if="m.personStatus" class="truncate text-[12px] text-muted">· {{ (m.personStatus.emoji ?? '') + ' ' + m.personStatus.text }}</span><AgentBadge v-if="m.kind === 'agent'" class="ml-auto" />
      </li>
    </ul>
    <div v-if="waitingHere.length" class="flex items-center gap-1.5 px-2 pb-1.5 text-[12.5px] text-muted" data-testid="scheduled-here">
      <Clock :size="13" aria-hidden="true" />{{ waitingHere.length === 1 ? `1 message scheduled here for ${dueLabel(waitingHere[0].sendAt, new Date())}` : `${waitingHere.length} messages scheduled here` }}
      <button type="button" class="cursor-pointer border-0 bg-transparent p-0 text-[12.5px] font-medium text-accent-text" @click="router.push('/later?tab=scheduled')">See {{ waitingHere.length === 1 ? 'it' : 'them' }}</button>
    </div>
    <!-- the refresh's slim composer: a 44px pill that grows as you type, a neutral border tinted only while you type in it, a round send -->
    <div class="rounded-composer border bg-card-bg transition-colors focus-within:border-accent/60" :class="tone === 'private' ? 'border-private-line' : 'border-border-strong'" data-testid="composer-box">
    <slot name="top" />
    <div v-if="formatting" class="flex flex-wrap gap-0.5 border-b border-border px-2 py-1" role="toolbar" aria-label="Formatting" data-testid="composer-formatting">
      <Button variant="toolbar-icon" size="icon-sm" class="size-7" aria-label="Bold" title="Bold" @mousedown.prevent @click="wrap('**')"><Bold :size="14" /></Button>
      <Button variant="toolbar-icon" size="icon-sm" class="size-7" aria-label="Italic" title="Italic" @mousedown.prevent @click="wrap('_')"><Italic :size="14" /></Button>
      <Button variant="toolbar-icon" size="icon-sm" class="size-7" aria-label="Strikethrough" title="Strikethrough" @mousedown.prevent @click="wrap('~~')"><Strikethrough :size="14" /></Button>
      <span class="mx-1 my-1.5 w-px bg-border" />
      <Button variant="toolbar-icon" size="icon-sm" class="size-7" aria-label="Code" title="Code" @mousedown.prevent @click="wrap('`')"><Code :size="14" /></Button>
      <Button variant="toolbar-icon" size="icon-sm" class="size-7" aria-label="Code block" title="Code block" @mousedown.prevent @click="wrap('```\n', '\n```', true)"><SquareCode :size="14" /></Button>
      <Button variant="toolbar-icon" size="icon-sm" class="size-7" aria-label="Link" title="Link" @mousedown.prevent @click="wrap('[', '](https://)')"><Link :size="14" /></Button>
      <Button variant="toolbar-icon" size="icon-sm" class="size-7" aria-label="List" title="List" @mousedown.prevent @click="listLine"><List :size="14" /></Button>
    </div>
    <div v-if="files.length" class="flex flex-wrap gap-1.5 px-2.5 pt-2" data-testid="composer-files">
      <span v-for="f in files" :key="f.key" class="inline-flex max-w-full items-center gap-2 rounded-btn border border-border-strong px-2 py-1 text-[12.5px]" :data-file="f.name">
        <span class="grid size-6 shrink-0 place-items-center rounded-[6px] bg-accent-dim text-accent-text"><FileText :size="13" aria-hidden="true" /></span>
        <span class="grid min-w-0"><span class="truncate font-medium">{{ f.name }}</span><span class="text-[11.5px]" :class="f.error ? 'text-error-text' : 'text-muted'">{{ f.error ?? (f.id ? sizeOf(f.size) : 'Uploading…') }}</span></span>
        <button type="button" class="grid size-5 shrink-0 cursor-pointer place-items-center rounded-full border-0 bg-transparent text-muted hover:bg-text/7 hover:text-text" :aria-label="`Remove ${f.name}`" @click="dropFile(f.key)"><X :size="12" /></button>
      </span>
    </div>
    <div class="flex min-h-11 items-end gap-2 py-[7px] pr-2 pl-2">
      <input ref="picker" type="file" multiple class="hidden" data-testid="composer-file-input" @change="pickFiles" />
      <!-- + adds a file; in a channel with forms (Automations) it's a menu: a file, or one of its forms -->
      <DropdownMenu v-if="channelId != null && forms.length">
        <DropdownMenuTrigger as-child><Button variant="toolbar-icon" size="icon-sm" class="size-7 rounded-full" aria-label="Add" title="Add a file or fill in a form" data-testid="composer-plus"><Plus :size="15" /></Button></DropdownMenuTrigger>
        <DropdownMenuContent align="start" class="w-64">
          <DropdownMenuItem data-testid="composer-attach" @select="picker?.click()"><FileText />Add a file</DropdownMenuItem>
          <DropdownMenuSeparator /><DropdownMenuLabel class="text-[12px] text-muted">Forms</DropdownMenuLabel>
          <DropdownMenuItem v-for="f in forms" :key="f.id" :data-form="f.form!.title" @select="filling = f"><ClipboardList />{{ f.form!.title }}</DropdownMenuItem>
        </DropdownMenuContent>
      </DropdownMenu>
      <Button v-else-if="channelId != null" variant="toolbar-icon" size="icon-sm" class="size-7 rounded-full" aria-label="Add a file" title="Add a file (25 MB at most)" data-testid="composer-attach" @click="picker?.click()"><Plus :size="15" /></Button>
      <FormDialog v-if="filling" :form="filling" @close="filling = null" />
      <textarea ref="el" v-model="text" rows="1" :placeholder="placeholder" aria-label="Message" data-testid="composer"
        class="max-h-40 min-h-[24px] flex-1 resize-none border-0 bg-transparent py-[3px] text-sm text-text outline-none placeholder:text-muted" style="field-sizing: content" @keydown="onKey" />
      <Button variant="toolbar-icon" size="icon-sm" class="size-7 rounded-full max-sm:hidden" :class="formatting && 'text-text'" aria-label="Formatting" title="Formatting" :aria-pressed="formatting" data-testid="composer-format" @click="formatting = !formatting"><Type :size="14" /></Button>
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
      <Button size="icon-sm" class="size-7 rounded-full" :disabled="!ready" aria-label="Send" @click="send"><ArrowUp :size="15" /></Button>
    </div>
    </div>
    <p v-if="draftedWith" class="m-0 flex items-center gap-1.5 px-2 pt-1.5 text-[12.5px] text-muted" data-testid="drafted-with"><Pencil :size="12" aria-hidden="true" />Drafted with {{ draftedWith }}. It posts as you.</p>
    <slot name="under" :text="text" :give-to="giveTo" />
  </div>
</template>
