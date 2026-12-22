<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, provide, reactive, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { X, Maximize2, Minimize2, Link2, Check, ExternalLink, ChevronLeft, ArrowUp, MoreHorizontal, Users, Plus, Quote, PenLine } from 'lucide-vue-next'
import { documentDialog } from '@/documents'
import { post } from '@/api'
import { isPhone } from '@/layout'
import { activeTab, canvas, closeCanvas, closeTab, openInCanvas, tabKey } from '@/artifacts'
import { channelMembers, memberById, store } from '@/store'
import { avatarColor } from '@/avatarColors'
import { toast } from '@/toast'
import { bringEveryone, entryOf, follow, followingIn, loadPresence, othersOn, parseTab, presence, reportWhere, stopFollowing } from '@/presence'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import { findCanvasKind, type CanvasTab } from '@/canvas'
import { Button } from '@/components/ui/button'
import { Spinner } from '@/components/ui/spinner'
import { KindChip } from '@/components/ui/kind-chip'
import { newClientId } from '../../sending'
import { canvasData, loadCanvas } from '@/canvases'
import { boards, partsOf } from '@/whiteboard/agents'
import { madeFromPart, madeFromWords } from '@/whiteboard/turnInto'
import { CANVAS_HOST } from './bridge'
import { canvasAgent, canvasReply, personWithAgent } from '../threads/whoGets'
import CanvasFaces from './CanvasFaces.vue'
import PresenceStage from './PresenceStage.vue'
import VersionPicker from './VersionPicker.vue'

// The canvas host beside a thread's full view (mockup A), one for every canvas kind: a tab per open canvas (its identity is kind + id), its
// version picker, full screen, its own page, copy link, close; and "Ask … to change this…", which posts the person's reply in the thread
// quoting what they're looking at, with the mention of the agent that made it (an agent gets only what mentions it).
// The tab's canvas kind (@/canvas) gives its title, chip, body, its own buttons (an artifact's Download and
// Redact) and what a reply quotes; a frame kind's view may put words in the ask box and mark its tab (./bridge). On a phone it fills the
// screen, with a back button. Presence and follow (writing together, slice 1) work the same on every kind: faces in the header, dots on the
// tabs, and around the body (PresenceStage) pills, ticks, the follow bar and its frame; "Bring everyone here" is in the ⋯ menu.
// A canvas made from parts of a whiteboard (Turn into a Diagram or a Plan) says where it came from, under its header, and takes you back there.
// In an archived thread (`archived`) it's read only: nothing new opens, and nobody asks to change anything, since nobody posts there.
const props = defineProps<{ channelId: number; threadId: number; archived?: boolean }>()
const router = useRouter()
// a kind whose declaration hasn't arrived from the server yet draws nothing until it has
const kindOf = (t: CanvasTab) => findCanvasKind(t.kind)
const tabName = (t: CanvasTab) => kindOf(t)?.tab(t) ?? { title: '…', chip: t.kind }
const tab = computed(() => activeTab())
const view = computed(() => tab.value ? kindOf(tab.value)?.view(tab.value, { channelId: props.channelId, threadId: props.threadId, origin: location.origin }) ?? null : null)
// what a reply from the ask box says it quotes: "as it is now", "v2, “Ready for review”", "as it was at 14:31 today"
const quoteWords = computed(() => {
  const v = view.value
  if (!v || v.live || v.version === 0) return 'as it is now'
  const at = v.versions.find(x => x.version === v.version)
  return at?.mark === 'now' ? 'as it is now' : at?.quote ?? `v${v.version}`
})
const picked = computed({
  get: () => view.value?.version ?? 0,
  set: (n: number) => { if (tab.value) kindOf(tab.value)?.pickVersion(tab.value, n) },
})
// what a tab shows may need asking for again while the canvas is open (an artifact's or a frame's signed address lasts 30 minutes)
const refresh = setInterval(() => { for (const t of canvas.tabs) kindOf(t)?.load(t) }, 60_000)
onBeforeUnmount(() => clearInterval(refresh))

const copied = ref(false)
async function copy() {
  if (!view.value) return
  try { await navigator.clipboard.writeText(view.value.link) } catch { /* no clipboard: the link is still shown in the title */ }
  copied.value = true; setTimeout(() => { copied.value = false }, 1600)
}
const page = () => { if (view.value?.page) router.push(view.value.page) }

const text = ref(''), sending = ref(false), error = ref(''), ask$ = ref<HTMLInputElement | null>(null)
// a frame's reply(text) goes into the ask box for the person to send; its attention(label) puts a dot on its tab until it clears it
const attention = reactive<Record<string, string>>({})
provide(CANVAS_HOST, {
  reply(words) { text.value = words; void nextTick(() => ask$.value?.focus()) },
  attention(label) { const key = canvas.active; if (!key) return; if (label) attention[key] = label; else delete attention[key] },
})
// the box is for the agent that made the canvas, so what's sent mentions it; in a direct message with one agent there's no need
const thread = computed(() => store.feed.thread?.rootId === props.threadId ? store.feed.thread : null)
const channel = computed(() => store.channels.find(c => c.id === props.channelId) ?? null)
const inChannel = computed(() => channelMembers(channel.value))
const asked = computed(() => !view.value || channel.value?.kind === 'direct' && personWithAgent(inChannel.value) ? null : canvasAgent(view.value.madeBy, thread.value?.agents ?? [], thread.value?.replies ?? []))
const askName = computed(() => asked.value && asked.value.id !== view.value?.madeBy ? asked.value.handle : view.value?.agent)
const reply = computed(() => canvasReply(text.value.trim(), asked.value, inChannel.value.filter(m => m.kind === 'agent')))
const goesWith = computed(() => { const w = view.value?.ask ? view.value.ask.goesWith : `quoting “${view.value?.title}” ${quoteWords.value}`; return w ? `, ${w}.` : '.' })
// the same client id on every try until it sends, so a try whose answer was lost doesn't post the reply twice (sending.ts)
let clientId = newClientId()
async function ask() {
  const body = reply.value
  if (!text.value.trim() || !view.value || sending.value) return
  sending.value = true; error.value = ''
  try { await post(`/channels/${props.channelId}/posts`, { body, threadId: props.threadId, quote: view.value.quote, clientId }); text.value = ''; clientId = newClientId() }
  catch (e: any) { error.value = e?.message ?? 'Couldn\'t send it. Try again.' }
  finally { sending.value = false }
}
// ---- made from a whiteboard: "Made by researcher from Happy path on the whiteboard Retry flow, for Rosa" ----
const shown = computed(() => tab.value && tab.value.kind !== 'artifact' ? canvasData(tab.value.id) : null)
const madeFrom = computed(() => {
  const c = shown.value, f = c?.from
  if (!c || !f) return null
  const name = (id: number | null) => { const m = id != null ? memberById(id) : null; return m ? (m.kind === 'agent' ? m.handle : m.displayName.split(' ')[0]) : null }
  return { ...f, what: madeFromWords(f, partsOf(f.canvasId, canvasData(f.canvasId)?.whiteboard?.parts)), by: name(c.openedBy), for: c.behalf !== c.openedBy ? name(c.behalf) : null }
})
// the board's parts' words, for the section's name
watch(() => madeFrom.value?.canvasId, id => { if (id != null) void loadCanvas(id) }, { immediate: true })
function backToTheBoard() {
  const f = madeFrom.value, part = f ? madeFromPart(f) : null
  if (!f) return
  openInCanvas(props.threadId, f.canvasId, null, 'whiteboard')
  if (part) boards.focus = { canvasId: f.canvasId, part, at: Date.now() }
}

// ---- presence and follow ----
const tabTitle = (key: string) => { const t = parseTab(key); return t ? tabName({ ...t, version: null }).title : '…' }
const where = (key: string, label?: string) => label ?? `on ${tabTitle(key)}`
const hereOn = (t: CanvasTab) => othersOn(props.threadId, tabKey(t), store.meId).flatMap(e => { const m = memberById(e.memberId); return m ? [m] : [] })
const following = computed(() => followingIn(props.threadId))
const bringing = computed(() => presence.bringing === props.threadId)
watch(() => props.threadId, id => { void loadPresence(id); if (presence.following && presence.following.threadId !== id) stopFollowing() }, { immediate: true })
onBeforeUnmount(() => {
  reportWhere(props.threadId, null, null, null)
  if (followingIn(props.threadId) != null) stopFollowing()
  if (bringing.value) void bringEveryone(props.threadId, false)
})
function faceClicked(memberId: number) {
  if (following.value === memberId) { stopFollowing(); toast(`Stopped following ${memberById(memberId)?.displayName.split(' ')[0] ?? 'them'}`); return }
  if (bringing.value) void bringEveryone(props.threadId, false)
  follow(props.threadId, memberId)
}
// following someone: their tab is yours, opened if you hadn't
watch(() => following.value != null ? entryOf(props.threadId, following.value)?.tab ?? null : null, key => {
  const t = key ? parseTab(key) : null
  if (t && key !== canvas.active) openInCanvas(props.threadId, t.id, null, t.kind)
}, { immediate: true })
function pick(t: CanvasTab) {
  const key = tabKey(t)
  if (following.value != null && entryOf(props.threadId, following.value)?.tab !== key) { const id = following.value; stopFollowing(); toast(`Stopped following ${memberById(id)?.displayName.split(' ')[0] ?? 'them'}`) }
  canvas.active = key
}
function bring() {
  if (bringing.value) { void bringEveryone(props.threadId, false); toast('Stopped bringing everyone here'); return }
  void bringEveryone(props.threadId, true)
  toast('Everyone in these canvases now follows you. Each can stop at any time.')
}

function onKey(e: KeyboardEvent) { if (e.key === 'Escape' && canvas.full) canvas.full = false }
onMounted(() => window.addEventListener('keydown', onKey))
onBeforeUnmount(() => window.removeEventListener('keydown', onKey))
watch(tab, t => { if (t) kindOf(t)?.load(t) }, { immediate: true })
</script>
<template>
  <aside class="flex min-h-0 min-w-0 flex-col bg-panel-bg" aria-label="Canvas" data-testid="canvas" :data-kind="tab?.kind"
    :data-artifact="tab?.kind === 'artifact' ? tab.id : undefined" :data-canvas="tab && tab.kind !== 'artifact' ? tab.id : undefined" :data-version="view?.version">
    <div class="thin-scrollbar flex shrink-0 items-end gap-0.5 overflow-x-auto border-b border-border px-2.5 pt-2" role="tablist">
      <Button v-if="isPhone" variant="toolbar-icon" size="toolbar" class="mb-1 mr-1" aria-label="Back to the thread" data-testid="canvas-back" @click="closeCanvas"><ChevronLeft :size="18" /></Button>
      <div v-for="t in canvas.tabs" :key="tabKey(t)" role="tab" :aria-selected="tabKey(t) === canvas.active" tabindex="0" data-testid="canvas-tab" :data-kind="t.kind"
        :data-artifact="t.kind === 'artifact' ? t.id : undefined" :data-canvas="t.kind !== 'artifact' ? t.id : undefined" :title="attention[tabKey(t)]"
        class="-mb-px flex max-w-[240px] cursor-pointer items-center gap-1.5 rounded-t-[8px] border border-b-0 px-2.5 py-1.5 text-[12.5px] whitespace-nowrap"
        :class="tabKey(t) === canvas.active ? 'border-border bg-card-bg text-text' : 'border-transparent text-muted hover:text-text'"
        @click="pick(t)" @keydown.enter="pick(t)">
        <KindChip :label="tabName(t).chip" /><span class="min-w-0 truncate">{{ tabName(t).title }}</span>
        <span v-if="tabName(t).waiting" class="size-2 shrink-0 rounded-full border-[1.5px] border-idle" :title="tabName(t).waiting" :aria-label="tabName(t).waiting" data-testid="canvas-tab-waiting" />
        <span v-if="hereOn(t).length" class="flex items-center gap-0.5" data-testid="canvas-tab-here" :aria-label="`${hereOn(t).map(m => m.displayName).join(', ')} here`">
          <i v-for="m in hereOn(t)" :key="m.id" class="size-1.5 shrink-0" :class="m.kind === 'agent' ? 'rounded-[2px]' : 'rounded-full'" :style="{ background: avatarColor(m.id) }" :title="m.displayName" /></span>
        <span v-if="attention[tabKey(t)]" class="size-1.5 shrink-0 rounded-full bg-accent" :aria-label="attention[tabKey(t)]" data-testid="canvas-tab-attention" />
        <button type="button" class="ml-0.5 grid size-4 cursor-pointer place-items-center rounded-[4px] border-0 bg-transparent p-0 text-muted opacity-70 hover:bg-text/8 hover:opacity-100" :aria-label="`Close ${tabName(t).title}`" data-testid="canvas-tab-close" @click.stop="closeTab(tabKey(t))"><X :size="12" /></button>
      </div>
      <button v-if="!archived" type="button" class="mb-1 ml-1 grid size-7 shrink-0 cursor-pointer place-items-center self-center rounded-btn border-0 bg-transparent text-muted hover:bg-text/6 hover:text-text" aria-label="Open a document or a whiteboard" title="Open a document or a whiteboard" data-testid="canvas-open-document" @click="documentDialog.threadId = threadId"><Plus :size="15" /></button>
    </div>
    <template v-if="view">
      <div class="flex shrink-0 flex-wrap items-center gap-2 border-b border-border px-3 py-2 text-[12.5px] text-muted">
        <b class="min-w-0 truncate text-[13.5px] font-semibold text-text" data-testid="canvas-title">{{ view.title }}</b>
        <span v-if="view.live" class="inline-flex items-center gap-[5px] rounded-full bg-running/14 px-2 text-[12px] leading-5 whitespace-nowrap text-running-text" data-testid="canvas-live"><span class="live-glyph" aria-hidden="true"><i /><i /><i /><i /></span>live</span>
        <VersionPicker v-else v-model="picked" :versions="view.versions" @open="tab && kindOf(tab)?.refresh?.(tab)" />
        <span v-if="view.offline" class="inline-flex items-center gap-1.5 whitespace-nowrap text-idle-text" data-testid="canvas-byline"><span class="size-2 shrink-0 rounded-full border-[1.5px] border-idle" aria-hidden="true" />{{ view.offline }}</span>
        <span v-else class="whitespace-nowrap" data-testid="canvas-byline">{{ view.byline ?? `by ${view.by}` }}</span>
        <span class="ml-auto flex items-center gap-1">
          <CanvasFaces :thread-id="threadId" :tab="canvas.active" :where="where" @follow="faceClicked" />
          <Button v-if="!isPhone" variant="outline" size="toolbar" :aria-label="canvas.full ? 'Leave full screen' : 'Full screen'" :title="canvas.full ? 'Leave full screen' : 'Full screen'" data-testid="canvas-full" @click="canvas.full = !canvas.full">
            <Minimize2 v-if="canvas.full" :size="14" /><Maximize2 v-else :size="14" /></Button>
          <Button v-if="view.page" variant="outline" size="toolbar" aria-label="Open full view" title="Open full view: the artifact on its own page" data-testid="canvas-page" @click="page"><ExternalLink :size="14" /></Button>
          <Button variant="outline" size="toolbar" :aria-label="copied ? 'Link copied' : 'Copy link'" :title="copied ? 'Link copied' : 'Copy link'" data-testid="canvas-copy" :data-copied="copied || undefined" @click="copy">
            <Check v-if="copied" :size="14" class="text-running-text" /><Link2 v-else :size="14" /></Button>
          <template v-for="act in view.actions" :key="act.testid">
            <Button v-if="act.href" as="a" :href="act.href" variant="outline" size="toolbar" :aria-label="act.label" :title="act.label" :data-testid="act.testid"><component :is="act.icon" :size="14" /></Button>
            <Button v-else variant="outline" size="toolbar" :aria-label="act.label" :title="act.label" :data-testid="act.testid" @click="act.run?.()"><component :is="act.icon" :size="14" /></Button>
          </template>
          <DropdownMenu>
            <DropdownMenuTrigger as-child>
              <Button variant="outline" size="toolbar" aria-label="More" title="More" data-testid="canvas-more"><MoreHorizontal :size="14" /></Button>
            </DropdownMenuTrigger>
            <DropdownMenuContent align="end" class="min-w-[250px]">
              <DropdownMenuItem data-testid="canvas-bring" @select="bring"><Users :size="14" />{{ bringing ? 'Stop bringing everyone here' : 'Bring everyone here' }}<small class="ml-auto text-[11.5px] text-muted">people only</small></DropdownMenuItem>
              <DropdownMenuItem v-for="m in view.menu ?? []" :key="m.testid" :data-testid="m.testid" @select="m.run">{{ m.label }}</DropdownMenuItem>
            </DropdownMenuContent>
          </DropdownMenu>
          <Button variant="outline" size="toolbar" aria-label="Close the canvas" title="Close" data-testid="canvas-close" @click="closeCanvas"><X :size="14" /></Button>
        </span>
      </div>
      <div v-if="madeFrom" class="flex shrink-0 items-center gap-2 border-b border-border bg-accent-dim px-3 py-1.5 text-[12.5px] text-muted" data-testid="canvas-made-from" :data-board="madeFrom.canvasId">
        <PenLine :size="14" class="shrink-0 text-accent-text" aria-hidden="true" />
        <span class="min-w-0 flex-1 leading-[1.4]">Made<template v-if="madeFrom.by"> by {{ madeFrom.by }}</template> from <b class="font-semibold text-text">{{ madeFrom.what }}</b> on the whiteboard <b class="font-semibold text-text">{{ madeFrom.title }}</b><template v-if="madeFrom.for">, for {{ madeFrom.for }}</template></span>
        <Button variant="outline" size="sm" class="h-7 shrink-0 px-2.5 text-[12px]" data-testid="canvas-made-from-open" @click="backToTheBoard">{{ madeFrom.section ? 'Open the section' : 'Show on the board' }}</Button>
      </div>
      <PresenceStage :thread-id="threadId" :tab="canvas.active" :where="where"><component :is="view.body" :key="canvas.active ?? ''" v-bind="view.props" /></PresenceStage>
      <form v-if="!archived" class="grid shrink-0 gap-1.5 border-t border-border px-3 py-2.5" @submit.prevent="ask">
        <!-- the refresh's slim composer, like the thread's: a pill with a neutral border, the accent only while typing, a round send -->
        <div class="rounded-composer border border-border-strong bg-card-bg transition-colors focus-within:border-accent/60">
          <div v-if="view.ask?.line" class="flex min-w-0 items-center gap-1.5 border-b border-border px-4 pt-2 pb-1.5 text-[12px] text-muted" data-testid="canvas-ask-quote">
            <Quote :size="12" class="shrink-0" /><span class="min-w-0 truncate">{{ view.ask.line.lead }} <b class="font-semibold text-text">{{ view.ask.line.strong }}</b> {{ view.ask.line.rest }}</span>
          </div>
          <div class="flex min-h-11 items-center gap-2 py-[7px] pr-2 pl-4">
            <input ref="ask$" v-model="text" class="min-w-0 flex-1 border-0 bg-transparent text-sm text-text outline-none placeholder:text-muted" :placeholder="view.ask?.placeholder ?? `Ask ${askName} to change this…`" :aria-label="view.ask?.placeholder.replace(/…$/, '') ?? `Ask ${askName} to change this`" data-testid="canvas-ask" />
            <Button type="submit" size="icon-sm" class="size-7 rounded-full" :disabled="!text.trim() || sending" aria-label="Send" data-testid="canvas-send"><ArrowUp :size="15" /></Button>
          </div>
        </div>
        <div class="px-2 text-[12px] text-muted" :class="error && 'text-error-text'" data-testid="canvas-ask-under"><template v-if="error">{{ error }}</template><template v-else-if="asked && (!text.trim() || reply !== text.trim())">Posts in the thread as <b class="font-medium text-text">@{{ asked.handle }}</b> and your words{{ goesWith }}</template><template v-else>Goes into the thread as your reply{{ goesWith }}</template></div>
      </form>
    </template>
    <div v-else class="grid flex-1 place-items-center"><Spinner /></div>
  </aside>
</template>
