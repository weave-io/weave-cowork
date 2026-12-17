<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { Zap, MessagesSquare, ClipboardList } from 'lucide-vue-next'
import { runLine, type AutomationPostMeta, type ApprovalMeta } from '../automations'
import { ShieldCheck as ApprovalIcon, Clock as ClockIcon } from 'lucide-vue-next'
import AutomationBadge from './AutomationBadge.vue'
import DraftCard from './automations/DraftCard.vue'
import { Check, X, FileText, Pencil, Search, Terminal, Wrench, Globe, Trash2, Brain, MessageSquare, ShieldQuestion, Link2, ListChecks, SmilePlus } from 'lucide-vue-next'
import type { Component } from 'vue'
import type { Post } from '../types'
import { authorById, memberById, handles, store, channelLabel } from '../store'
import { renderBody } from '../render'
import { post as postApi, put, del } from '../api'
import { toggled } from '../reactions'
import ReactionBar from './ReactionBar.vue'
import ReactionPicker from './ReactionPicker.vue'
import PostEditor from './PostEditor.vue'
import EditHistory from './EditHistory.vue'
import PostMenu from './PostMenu.vue'
import { Pin, CircleStop } from 'lucide-vue-next'
import { stoppedLineDetail } from '../sandbox-stopped'
import TalkPrivatelyPicker from './threads/TalkPrivatelyPicker.vue'
import AboutCard from './threads/AboutCard.vue'
import { aboutOf, chipsInto, citeChip, citesOf, openAbout } from '../sideConversations'
import { DropdownMenu, DropdownMenuContent, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import { MessageSquareLock } from 'lucide-vue-next'
import { toast } from '../toast'
import { statusLine } from '../status'

import { formatTime } from '@/lib/format'
import { Button } from '@/components/ui/button'
import { Spinner } from '@/components/ui/spinner'
import MemberAvatar from './MemberAvatar.vue'
import AgentBadge from './AgentBadge.vue'
import ServiceBadge from './ServiceBadge.vue'
import { fromLine } from '../services'
import SandboxCard from './SandboxCard.vue'
import OutcomeCard from './OutcomeCard.vue'
import MemoryCard from './MemoryCard.vue'
import ArtifactCard from './artifacts/ArtifactCard.vue'
import CanvasCard from './canvas/CanvasCard.vue'
import QuoteLine from './artifacts/QuoteLine.vue'
import ThreadStatusPill from './ThreadStatusPill.vue'
import ThreadDot from './threads/ThreadDot.vue'
import PrivateLine from './PrivateLine.vue'
import { accessAskAnswered, accessAskWhy, lookupsOf, accessItems, accessLine } from './threads/access'
import { turnUsageLine } from './threads/session'
import { canvas as canvasState, openInCanvas, threadCanvases } from '../artifacts'
import { canvasData, loadCanvas } from '../canvases'
import { boardChip, boardChipsInto, boardCitesOf, boardOf, boards as boardFocus, partsOf } from '../whiteboard/agents'
import { side } from '../sideConversations'
import { threadPath } from '../threads'

const props = defineProps<{ post: Post; inThread?: boolean }>()
const emit = defineEmits<{ 'open-thread': [id: number] }>()
const author = computed(() => authorById(props.post.authorId))
// a service's post says which job it came from ("from deploy.yml on main"), from what its token said
const from = computed(() => author.value?.kind === 'service' ? fromLine(meta.value.service) : null)
const time = computed(() => formatTime(props.post.createdAt))
// an agent's answer in a side conversation (slice 3): the posts it cites ("[post 221]") come out of its text and show as chips under it
const sideAbout = computed(() => authorById(props.post.authorId)?.kind === 'agent' ? aboutOf(props.post) : null)
// an agent's post in a thread with a whiteboard (whiteboard slice 2): the parts it cites ("[b2]") show as chips that take you to them on the board
const boardThread = computed(() => {
  if (authorById(props.post.authorId)?.kind !== 'agent') return null
  const id = sideAbout.value?.threadId ?? props.post.threadId
  return [store.feed.thread, side.feed?.thread].find(t => t != null && t.rootId === id) ?? null
})
const threadBoards = computed(() => {
  const t = boardThread.value
  return t ? threadCanvases([t.root, ...t.replies]).filter(c => c.kind === 'whiteboard').map(c => ({ id: c.id, parts: partsOf(c.id, canvasData(c.id)?.whiteboard?.parts) })) : []
})
watch(() => threadBoards.value.map(b => b.id).join(), () => { for (const b of threadBoards.value) void loadCanvas(b.id) }, { immediate: true })
const html = computed(() => {
  const about = sideAbout.value, boards = threadBoards.value
  let body = props.post.body
  if (boards.length) body = boardCitesOf(body).text
  if (about) body = citesOf(body).text
  let out = renderBody(body, handles.value)
  if (about) out = chipsInto(out, id => citeChip(id, about.threadId, authorById, formatTime))
  if (boards.length) out = boardChipsInto(out, id => { const b = boardOf(id, boards); return boardChip(id, b, boards.find(x => x.id === b)?.parts?.[id]) })
  return out
})
// a cite opens the post it names in the thread the side conversation is about (beside it: the Thread tab, lit); a board cite opens the board
// beside its thread and goes to the part
function onBodyClick(e: MouseEvent) {
  const el = e.target as HTMLElement | null
  const part = el?.closest<HTMLElement>('[data-board-cite]')
  if (part) { openBoardAt(part.dataset.boardCite!, part.dataset.board ? Number(part.dataset.board) : null); return }
  const cite = el?.closest<HTMLElement>('[data-cite]')
  if (cite && sideAbout.value) openAbout(router, sideAbout.value.threadId, Number(cite.dataset.cite))
}
function openBoardAt(part: string, board: number | null) {
  const t = boardThread.value
  if (board == null || !t) return
  boardFocus.focus = { canvasId: board, part, at: Date.now() }
  if (canvasState.host === t.rootId) openInCanvas(t.rootId, board, null, 'whiteboard')
  else router.push({ path: threadPath(t.root.channelId, t.rootId), query: { canvas: String(board) } })
}
const meta = computed(() => props.post.meta ?? {})
const owner = computed(() => memberById(meta.value.ownerId))
// who answers: an agent's owner, or for a team agent whoever started the thread; the project's leads too, once that person has had their time
const isOwner = computed(() => meta.value.ownerId === store.meId || ((meta.value.leadIds ?? []).includes(store.meId) && Date.now() >= (meta.value.leadAfter ?? Infinity)))
const allow = computed(() => (meta.value.options ?? []).filter((o: any) => o.kind?.startsWith('allow')))
const reject = computed(() => (meta.value.options ?? []).find((o: any) => o.kind?.startsWith('reject')))
const answer = (optionId: string | null) => postApi(`/posts/${props.post.id}/answer`, { optionId }).catch(() => {})
const answered = computed(() => (meta.value.options ?? []).find((o: any) => o.id === meta.value.answer)?.name)
// a lead may answer a team agent's ask once whoever started the thread has had their time
const leadLater = computed(() => (meta.value.leadIds ?? []).length && meta.value.leadAfter && Date.now() < meta.value.leadAfter
  ? `a lead can answer from ${new Date(meta.value.leadAfter).toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' })}` : '')
// a thread stopped at its budget: the project's leads can raise its cap
const canRaise = computed(() => !!meta.value.budget && meta.value.scope === 'thread' && ((meta.value.leadIds ?? []).includes(store.meId) || store.isAdmin))
const raise = () => postApi(`/threads/${props.post.threadId}/budget/raise`, {}).catch(() => {})
const toolIcons: Record<string, Component> = { read: FileText, edit: Pencil, search: Search, execute: Terminal, fetch: Globe, delete: Trash2, think: Brain }
const toolIcon = computed(() => meta.value.outside ? ListChecks : toolIcons[meta.value.toolKind] ?? Wrench)
// Connections: an agent asks for access to a repository (the Ask contract). Whoever answers allows it for this task or denies it; a lead may also
// allow it for the project. Everyone else sees whom it waits for, and a lead when they may answer.
const access = computed(() => props.post.kind === 'ask' && meta.value.about === 'access')
const leadsOnly = computed(() => meta.value.leadsOnly as string | null)
const isProjectLead = computed(() => (meta.value.projectLeadIds ?? []).includes(store.meId))
const accessButtons = computed(() => (meta.value.options ?? []).filter((o: any) => o.id !== leadsOnly.value || isProjectLead.value))
const answeredBy = computed(() => memberById(meta.value.answeredBy ?? meta.value.ownerId)?.displayName ?? owner.value?.displayName ?? 'Someone')
const accessLater = computed(() => {
  if (!(meta.value.leadIds ?? []).includes(store.meId) || !meta.value.leadAfter || Date.now() >= meta.value.leadAfter) return ''
  return `you can answer from ${formatTime(meta.value.leadAfter)}${isProjectLead.value ? ', and allow it for the project' : ''}`
})
// a tool row that ran git against a repository this task may reach: what lets it (the access it used, and how long it lasts); a row for what
// an agent did in an outside tool through the tool gateway says as whom, and who asked ("as CoWork · asked by Rosa")
// what CoWork looked up first to place an outside tool call, for lines under its row
const lookups = computed(() => props.post.kind === 'tool' && meta.value.outside ? lookupsOf(meta.value) : [])
const via = computed(() => {
  if (props.post.kind === 'tool' && meta.value.outside) return meta.value.via as string | null
  if (props.post.kind !== 'tool' || !/\bgit\s+(clone|fetch|pull|push|ls-remote)\b/.test(props.post.body)) return null
  const items = accessItems(store.feed.thread?.agents ?? []).filter(i => i.state === 'granted' || i.state === 'standing' || i.state === 'ended')
  const hit = items.find(i => props.post.body.toLowerCase().includes(i.resource.toLowerCase())) ?? (items.length === 1 ? items[0] : null)
  return hit ? accessLine(hit).split(' · ')[0] : null
})
// Artifacts: an agent's action on a canvas that asks first (merge a pull request through the Forge's canvas). Whoever answers for the agent
// gets Allow and Deny, and can open the canvas; everyone else sees whom it waits for; once answered, the card says what came of it.
const router = useRouter()
const canvasAsk = computed(() => props.post.kind === 'ask' && meta.value.about === 'canvas-action')
const askDetails = computed(() => (meta.value.details ?? {}) as { canvasId?: number; canvas?: string; kind?: string; kindLabel?: string; action?: string; input?: string | null })
const askWhy = computed(() => [meta.value.why, askDetails.value.input].filter(Boolean).join(' · '))
const askOutcome = computed(() => meta.value.outcome === 'acted' ? meta.value.outcomeText : meta.value.outcome ? `it didn't happen: ${meta.value.outcomeText}` : null)
function openAskedCanvas() {
  const root = props.post.threadId!, d = askDetails.value
  if (d.canvasId == null) return
  if (canvasState.host === root) openInCanvas(root, d.canvasId, null, d.kind ?? 'canvas')
  else router.push({ path: threadPath(props.post.channelId, root), query: { canvas: String(d.canvasId) } })
}
// edits (slice 3): your own message, edited in place; "edited" opens its history
const reactable = computed(() => ['text', 'outcome', 'artifact', 'canvas'].includes(props.post.kind))
const pinnedBy = computed(() => props.post.pinnedBy != null ? (props.post.pinnedBy === store.meId ? 'you' : memberById(props.post.pinnedBy)?.displayName ?? 'someone') : null)
const mine = computed(() => props.post.authorId === store.meId && props.post.kind === 'text')
const editing = ref(false)
const history = ref(false)
// where the message is, as its edit history says it: "#checkout-app", or "the conversation with researcher" (never a direct message's stored name)
const channelName = computed(() => store.channels.find(c => c.id === props.post.channelId)?.kind === 'direct' ? `the conversation with ${channelLabel(props.post.channelId)}` : channelLabel(props.post.channelId))
// side conversations (slice 1): talk privately with an agent about this post's thread; not in a direct message, which is private already
const talkable = computed(() => reactable.value && store.channels.find(c => c.id === props.post.channelId)?.kind !== 'direct')
const talkLabel = computed(() => props.post.authorId === store.meId ? 'your message' : `${author.value?.kind === 'agent' ? author.value.handle : author.value?.displayName ?? 'this'}'s message`)
// an agent's answer in a thread: ✅ and 🛑 are signals it acts on (slice 2)
const agentAnswer = computed(() => author.value?.kind === 'agent' && props.post.threadId != null && props.post.kind === 'text')
// reactions (everyday conversation, slice 1): shown at once, then as the server recorded them; the live update follows for everyone else
async function react(emoji: string) {
  const before = props.post.reactions ?? []
  const mine = before.find(r => r.emoji === emoji)?.memberIds.includes(store.meId)
  props.post.reactions = toggled(before, emoji, store.meId)
  try { props.post.reactions = (await (mine ? del : put)(`/posts/${props.post.id}/reactions/${encodeURIComponent(emoji)}`)).reactions }
  catch { props.post.reactions = before }
}
// an automation's instruction (Automations): the line that says which automation gave the work to which agent, for whom, then the instruction
const automation = computed(() => (author.value?.kind === 'automation' && meta.value.automation && !meta.value.automation.kind ? meta.value.automation : null) as AutomationPostMeta | null)
// an automation's approval (Automations): only who answers for the run answers; everyone else sees whom it waits for
const draft = computed(() => (author.value?.kind === 'automation' && meta.value.automation?.kind === 'draft' ? meta.value.automation : null) as AutomationPostMeta | null)
const approval = computed(() => (props.post.kind === 'approval' ? meta.value.approval : null) as ApprovalMeta | null)
const approving = ref(false)
async function answerApproval(answer: 'yes' | 'no') {
  approving.value = true
  try { await postApi(`/approvals/${props.post.id}/answer`, { answer }) } catch (e) { toast(e instanceof Error ? e.message : 'Try again.') }
  approving.value = false
}
const approvalRoute = computed(() => approval.value ? `/p/${store.automations.find(a => a.id === approval.value!.automationId)?.projectId ?? 0}/automations/${approval.value.automationId}` : '')
// an agent's answer an automation posted: "via Friday digest"
const viaAutomation = computed(() => (props.post.kind === 'text' && author.value?.kind === 'agent' ? meta.value.via : undefined) as { automationId: number; name: string; n: number } | undefined)
const viaRoute = computed(() => viaAutomation.value ? `/p/${store.automations.find(a => a.id === viaAutomation.value!.automationId)?.projectId ?? 0}/automations/${viaAutomation.value.automationId}/runs/${viaAutomation.value.n}` : '')
const automationAgent = computed(() => automation.value?.agentId != null ? memberById(automation.value.agentId)?.handle ?? null : null)
const grouped = computed(() => automation.value?.grouped ?? null)
const groupedBy = computed(() => grouped.value?.authorId != null ? authorById(grouped.value.authorId)?.displayName ?? 'Someone' : 'Someone')
const automationRoute = computed(() => automation.value ? `/p/${store.automations.find(a => a.id === automation.value!.id)?.projectId ?? 0}/automations/${automation.value.id}` : '')
// an agent this person mentioned here didn't take it: the line only they see, under the post
const lines = computed(() => store.privateLines.filter(l => l.postId === props.post.id))
</script>

<template>
  <!-- a tool call: one compact row, like Fleet's tool rows -->
  <details v-if="post.kind === 'tool' && meta.output" class="my-0.5 ml-[54px] max-w-[560px] text-[13px] text-muted" data-testid="tool-row" data-setup="true">
    <summary class="flex cursor-pointer list-none items-center gap-2 py-0.5 transition-colors hover:text-text">
      <Terminal :size="13" class="shrink-0 text-muted" aria-hidden="true" /><span class="font-mono text-[11.5px] text-muted">setup</span>
      <span class="min-w-0 truncate font-mono text-[12px]">{{ post.body.replace(/^setup: /, '') }}</span>
      <span class="flex shrink-0 items-center gap-1 text-[12px]" :class="meta.status === 'failed' ? 'text-error-text' : 'text-running-text'"><Check v-if="meta.status === 'completed'" :size="13" aria-label="Done" /><template v-else><X :size="13" aria-hidden="true" />failed</template></span>
    </summary>
    <pre class="m-0 mt-0.5 ml-[6px] max-h-48 overflow-auto border-0 border-l border-border bg-transparent py-0.5 pl-3.5 font-mono text-[11.5px] whitespace-pre-wrap text-muted" data-testid="setup-output">{{ meta.output }}</pre>
  </details>
  <div v-else-if="post.kind === 'tool'">
  <div class="my-0.5 ml-[54px] flex max-w-[560px] items-center gap-2 rounded-card border border-border bg-card-bg px-2.5 py-1 text-[12.5px]" data-testid="tool-row">
    <component :is="toolIcon" :size="13" class="shrink-0 text-muted" aria-hidden="true" />
    <span v-if="!meta.outside && (meta.toolKind || 'tool') !== post.body.toLowerCase()" class="font-mono text-[11.5px] text-muted">{{ !meta.toolKind || meta.toolKind === 'other' ? 'tool' : meta.toolKind }}</span>
    <!-- what an agent did in an outside tool reads in full; what lets it gives way when the row is narrow -->
    <span class="truncate text-[12px]" :class="meta.outside ? 'max-w-full shrink-0' : 'min-w-0 font-mono'" :data-testid="meta.outside ? 'outside-tool-row' : undefined">{{ post.body }}</span>
    <span v-if="via" class="ml-auto inline-flex items-center gap-1 rounded-full border border-border px-[7px] text-[11.5px] leading-[18px] whitespace-nowrap text-muted max-sm:hidden" :class="meta.outside ? 'min-w-0 shrink overflow-hidden' : 'shrink-0'" data-testid="tool-via"><Link2 :size="11" class="shrink-0" aria-hidden="true" /><span class="truncate">{{ via }}</span></span>
    <span class="flex shrink-0 items-center gap-1 text-[12px]" :class="[!via && 'ml-auto', meta.status === 'failed' ? 'text-error-text' : meta.status === 'completed' ? 'text-running-text' : 'text-muted']">
      <Check v-if="meta.status === 'completed'" :size="13" aria-label="Done" />
      <template v-else-if="meta.status === 'failed'"><X :size="13" aria-hidden="true" />failed</template>
      <template v-else><Spinner size="xs" />running…</template>
    </span>
  </div>
  <!-- Connections: what CoWork asked the service first to place the call (a file's shared drive), under the row it placed -->
  <div v-for="(l, i) in lookups" :key="i" class="ml-[54px] flex max-w-[560px] items-center gap-1.5 py-0.5 pl-[30px] text-[12px] text-muted" data-testid="tool-lookup">
    <Search :size="12" class="shrink-0" aria-hidden="true" /><span>CoWork looked it up first: <span class="font-mono text-[11.5px]">{{ l.tool }}</span> said {{ l.said }}</span>
  </div>
  </div>

  <!-- Connections: the agent asks for access to a repository; only whoever answers for it can allow it (a lead also for the project) -->
  <div v-else-if="access" class="my-1.5 ml-[54px] max-w-[560px] rounded-card border px-3 py-2 text-[13px]"
    style="border-color: color-mix(in srgb, var(--idle) 45%, var(--border)); background: color-mix(in srgb, var(--idle) 8%, transparent)" data-testid="access-ask" :data-status="meta.status">
    <div class="flex items-center gap-1.5 text-[11px] font-semibold tracking-[0.05em] text-idle-text uppercase"><ShieldQuestion :size="13" aria-hidden="true" />{{ author?.displayName }} asks for access</div>
    <div class="mt-0.5"><b data-testid="access-ask-title">{{ post.body }}</b></div>
    <div class="text-[12.5px] text-muted" data-testid="access-ask-why">{{ accessAskWhy(meta) }}</div>
    <div v-if="meta.status === 'pending'" class="mt-2 flex flex-wrap items-center gap-2">
      <template v-if="isOwner">
        <Button v-for="o in accessButtons" :key="o.id" size="sm" :variant="o.id === 'task' ? 'default' : 'outline'" :data-answer="o.id" @click="answer(o.id)">{{ o.name }}</Button>
      </template>
      <span v-else class="text-[12.5px] text-muted"><span class="pulse" data-testid="ask-waiting">{{ author?.displayName }} is waiting for {{ owner?.displayName }}<template v-if="statusLine(owner)"> ({{ statusLine(owner) }})</template></span><template v-if="accessLater"> · {{ accessLater }}</template></span>
    </div>
    <div v-else class="mt-1 text-[12.5px] text-muted" data-testid="access-ask-answered">{{ accessAskAnswered(meta, answeredBy, author?.displayName ?? 'the agent') }}</div>
  </div>

  <!-- Artifacts: an agent's action on a canvas asks first; only whoever answers for the agent can allow it -->
  <div v-else-if="canvasAsk" class="my-1.5 ml-[54px] max-w-[560px] rounded-card border px-3 py-2 text-[13px]"
    style="border-color: color-mix(in srgb, var(--idle) 45%, var(--border)); background: color-mix(in srgb, var(--idle) 8%, transparent)" data-testid="canvas-action-ask" :data-status="meta.status">
    <div class="flex items-center gap-1.5 text-[11px] font-semibold tracking-[0.05em] text-idle-text uppercase"><ShieldQuestion :size="13" aria-hidden="true" />{{ author?.displayName }} asks</div>
    <div class="mt-0.5"><b data-testid="canvas-action-ask-title">{{ post.body }}</b><template v-if="askDetails.canvas"> (from the <button type="button" class="cursor-pointer border-0 bg-transparent p-0 text-[13px] text-accent-text hover:underline" data-testid="canvas-action-ask-canvas" @click="openAskedCanvas">{{ askDetails.canvas }} canvas</button>)</template></div>
    <div class="text-[12.5px] text-muted" data-testid="canvas-action-ask-why"><span class="font-mono text-[12px]">{{ askDetails.action }}</span><template v-if="askWhy"> · {{ askWhy }}</template></div>
    <div v-if="meta.status === 'pending'" class="mt-2 flex flex-wrap items-center gap-2">
      <template v-if="isOwner">
        <Button size="sm" data-answer="allow" @click="answer('allow')">Allow</Button>
        <Button size="sm" variant="outline" data-answer="deny" @click="answer('deny')">Deny</Button>
        <Button size="sm" variant="ghost" data-testid="canvas-action-ask-open" @click="openAskedCanvas">Open the canvas</Button>
      </template>
      <span v-else class="pulse text-[12.5px] text-muted" data-testid="ask-waiting">{{ author?.displayName }} is waiting for {{ owner?.displayName }}<template v-if="statusLine(owner)"> ({{ statusLine(owner) }})</template><template v-if="leadLater"> · {{ leadLater }}</template></span>
    </div>
    <div v-else class="mt-1 text-[12.5px] text-muted" data-testid="canvas-action-ask-answered">{{ meta.status === 'answered' ? `${answeredBy} chose “Allow”` : `${answeredBy} denied this` }}<template v-if="askOutcome"> · {{ askOutcome }}</template></div>
  </div>

  <!-- the agent asks permission: only its owner can answer -->
  <div v-else-if="post.kind === 'ask'" class="my-1.5 ml-[54px] max-w-[560px] rounded-card border px-3 py-2 text-[13px]"
    style="border-color: color-mix(in srgb, var(--idle) 45%, var(--border)); background: color-mix(in srgb, var(--idle) 8%, transparent)" data-testid="ask-card">
    <div class="flex items-center gap-1.5 text-[11px] font-semibold tracking-[0.05em] text-idle-text uppercase"><ShieldQuestion :size="13" aria-hidden="true" />{{ author?.displayName }} asks</div>
    <div v-if="meta.egress" class="mt-0.5" data-testid="ask-egress"><b>{{ author?.displayName }} wants to reach <code class="rounded-[4px] border border-border bg-card-bg px-1 font-mono text-[12px]">{{ meta.host }}</code></b>
      <div class="text-[12.5px] text-muted" data-testid="ask-why">{{ meta.why }}</div></div>
    <div v-else class="mt-0.5">{{ post.body }}</div>
    <div v-if="meta.status === 'pending'" class="mt-2 flex flex-wrap gap-1.5">
      <template v-if="isOwner">
        <Button v-for="o in allow" :key="o.id" size="sm" :variant="o.kind === 'allow_always' ? 'outline' : 'default'" :data-answer="o.id" @click="answer(o.id)">{{ o.name }}</Button>
        <Button size="sm" variant="outline" @click="answer(reject?.id ?? null)">Deny</Button>
      </template>
      <span v-else class="pulse text-[12.5px] text-muted" data-testid="ask-waiting">{{ author?.displayName }} is waiting for {{ owner?.displayName }}<template v-if="statusLine(owner)"> ({{ statusLine(owner) }})</template><template v-if="leadLater"> · {{ leadLater }}</template></span>
    </div>
    <div v-else class="mt-1 text-[12.5px] text-muted" data-testid="ask-answered">{{ meta.status === 'answered' ? `${owner?.displayName} chose “${answered ?? 'allow'}”` : meta.stopped ? `${owner?.displayName} stopped ${author?.displayName}'s turn` : `${owner?.displayName} denied this` }}</div>
  </div>

  <SandboxCard v-else-if="post.kind === 'sandbox'" :post="post" />

  <OutcomeCard v-else-if="post.kind === 'outcome'" :post="post" />

  <MemoryCard v-else-if="post.kind === 'memory'" :post="post" />

  <ArtifactCard v-else-if="post.kind === 'artifact'" :post="post" />
  <CanvasCard v-else-if="post.kind === 'canvas'" :post="post" />

  <!-- a done thread's sandbox stopped at once: its slot is free, its workspace stays (ideas/thread-lifecycle) -->
  <div v-else-if="post.kind === 'notice' && meta.sandboxStopped" class="my-1.5 ml-[54px] flex items-start gap-1.5 text-[12.5px] text-muted max-sm:ml-0" data-testid="sandbox-stopped">
    <CircleStop :size="13" class="mt-[3px] shrink-0" aria-hidden="true" /><span><b class="font-semibold text-text">{{ post.body }}</b> {{ stoppedLineDetail(meta.pool) }}</span></div>
  <div v-else-if="post.kind === 'notice' && meta.accessEnded" class="my-1.5 ml-[54px] flex items-center gap-1.5 text-[12.5px] text-running-text" data-testid="access-ended"><Check :size="13" aria-hidden="true" />{{ post.body }}</div>
  <div v-else-if="post.kind === 'notice'" class="my-1 ml-[54px] text-[12.5px] text-muted italic" data-testid="notice" :data-budget="meta.budget ? meta.scope : undefined">{{ author?.displayName }}: {{ post.body }}
    <Button v-if="canRaise" size="sm" variant="outline" class="ml-1.5 h-6 px-2 text-xs not-italic" data-testid="raise-cap" @click="raise">Raise this thread's cap</Button></div>

  <!-- an automation's instruction: which automation gave the work to which agent, whose it is, the run and where asks go; then what it said -->
  <DraftCard v-else-if="draft" :post-id="post.id" :meta="draft" />

  <!-- an automation's approval: it looks like an ask; the automation asks, not an agent -->
  <div v-else-if="approval" class="my-1.5 ml-[54px] max-w-[560px] rounded-card border px-3 py-2 text-[13px]" :data-post="post.id"
    style="border-color: color-mix(in srgb, var(--idle) 45%, var(--border)); background: color-mix(in srgb, var(--idle) 8%, transparent)" data-testid="approval-card" :data-status="approval.status">
    <div class="flex items-center gap-1.5 text-[11px] font-semibold tracking-[0.05em] text-idle-text uppercase"><ApprovalIcon :size="13" aria-hidden="true" />{{ approval.name }} asks{{ approval.forId === store.meId ? '' : ` ${approval.forName ?? ''}` }}</div>
    <div class="mt-0.5"><b data-testid="approval-question">{{ post.body }}</b></div>
    <template v-if="approval.status === 'pending'">
      <div class="text-[12.5px] text-muted">Step {{ approval.k }}<template v-if="approval.steps"> of {{ approval.steps }}</template>, an approval<template v-if="approval.expiresAt">. If nobody answers by {{ new Date(approval.expiresAt).toLocaleString([], { weekday: 'short', hour: 'numeric', minute: '2-digit' }) }}, this run ends there.</template></div>
      <div class="mt-2 flex flex-wrap items-center gap-1.5">
        <template v-if="approval.forId === store.meId">
          <Button size="sm" :disabled="approving" data-answer="yes" @click="answerApproval('yes')">{{ approval.yes }}</Button>
          <Button size="sm" variant="outline" :disabled="approving" data-answer="no" @click="answerApproval('no')">{{ approval.no }}</Button>
        </template>
        <span v-else class="pulse inline-flex items-center gap-1 text-[12.5px] text-muted" data-testid="approval-waiting"><ClockIcon :size="13" aria-hidden="true" />{{ approval.name }} is waiting for {{ approval.forName ?? 'who answers' }}</span>
      </div>
    </template>
    <div v-else class="mt-1 text-[12.5px] text-muted" data-testid="approval-answered">
      {{ approval.status === 'expired' ? 'Nobody answered in 24 hours, so this run ended here' : `${memberById(approval.answeredBy ?? 0)?.displayName ?? approval.forName} chose “${approval.status === 'given' ? approval.yes : approval.no}”` }}<template v-if="approval.answeredAt"> at {{ formatTime(approval.answeredAt) }}</template>
      · <RouterLink :to="`${approvalRoute}/runs/${approval.n}`" class="text-accent-text hover:underline">run {{ approval.n }}</RouterLink></div>
  </div>

  <!-- a post that joined this thread's run (the same commit within the window): one line, no prompt to show -->
  <div v-else-if="automation && grouped" class="my-1.5 ml-[54px] mr-2 max-w-[640px]" :data-post="post.id" data-testid="automation-grouped">
    <div class="automation-line">
      <MessagesSquare :size="14" class="shrink-0 text-accent-text" aria-hidden="true" />
      <span class="min-w-0">{{ grouped.postId == null ? `${automation.name} got another delivery` : `${groupedBy} posted again` }} at {{ formatTime(grouped.at) }}, and it was <b class="font-medium text-text">added to this thread</b>:
        {{ grouped.postId == null ? `the same ${(grouped as any).field ?? 'key'} ${grouped.key ?? ''}` : grouped.key?.startsWith('author:') ? 'the same author' : `the same commit ${grouped.key ?? ''}` }} within {{ grouped.window }} min ·
        <RouterLink :to="`${automationRoute}/runs/${automation.n}`" class="text-accent-text hover:underline">run {{ automation.n }}, grouped</RouterLink></span>
    </div>
  </div>
  <div v-else-if="automation" class="my-1.5 ml-[54px] mr-2 max-w-[640px]" :data-post="post.id" data-testid="automation-line">
    <div class="automation-line">
      <Zap :size="14" class="shrink-0 text-accent-text" aria-hidden="true" />
      <span class="min-w-0"><RouterLink :to="automationRoute" class="font-medium text-text hover:underline" data-testid="automation-line-name">{{ automation.name }}</RouterLink> gave this to <b class="font-medium text-text">{{ automationAgent ?? 'an agent' }}</b>
        · <RouterLink :to="`${automationRoute}/runs/${automation.n}`" class="text-muted hover:underline" data-testid="automation-line-run">{{ runLine(automation, automationAgent) }}</RouterLink></span>
    </div>
    <div class="mt-1 ml-[18px] text-[13px] whitespace-pre-wrap text-text/90" data-testid="automation-instruction">{{ post.body }}</div>
  </div>

  <div v-else class="group relative grid grid-cols-[32px_minmax(0,1fr)] gap-3 rounded-btn px-2.5 py-1.5 transition-colors hover:bg-text/4" :data-post="post.id">
    <MemberAvatar :member="author" class="mt-0.5" />
    <div class="min-w-0">
      <div class="flex flex-wrap items-baseline gap-[7px]">
        <b class="text-[13.5px] font-semibold">{{ author?.displayName ?? 'Someone' }}</b>
        <AgentBadge v-if="author?.kind === 'agent'" />
        <ServiceBadge v-else-if="author?.kind === 'service'" />
        <AutomationBadge v-else-if="author?.kind === 'automation'" />
        <span v-if="viaAutomation" class="text-xs text-muted" data-testid="post-via">via <RouterLink :to="viaRoute" class="text-accent-text hover:underline">{{ viaAutomation.name }}</RouterLink></span>
        <span v-if="from" class="text-xs text-muted" data-testid="service-from">{{ from }}</span>
        <span class="text-xs text-muted">{{ time }}</span>
        <span v-if="pinnedBy" class="inline-flex items-center gap-0.5 text-xs text-muted" data-testid="post-pinned"><Pin :size="11" aria-hidden="true" />pinned by {{ pinnedBy }}</span>
        <button v-if="post.editedAt" type="button" class="cursor-pointer border-0 bg-transparent p-0 text-xs text-muted underline decoration-dotted underline-offset-3 hover:text-text" data-testid="post-edited" @click="history = true">edited</button>
      </div>
      <QuoteLine v-if="meta.quote" :post="post" />
      <AboutCard v-if="meta.about" :about="meta.about" />
      <!-- a form's answers (Automations): its questions beside what was written -->
      <div v-if="meta.form" class="formpost" data-testid="form-post">
        <div class="mb-1 flex items-center gap-1.5 text-[13px] font-semibold"><ClipboardList :size="14" class="text-muted" aria-hidden="true" />{{ meta.form.title }}<span class="text-[12px] font-normal text-muted">· a form</span></div>
        <dl class="m-0 grid grid-cols-[minmax(90px,auto)_1fr] gap-x-4 gap-y-1 text-[13px]"><template v-for="(a, i) in meta.form.answers" :key="i"><dt v-if="a.value" class="text-muted">{{ a.label }}</dt><dd v-if="a.value" class="m-0 whitespace-pre-wrap">{{ a.value }}</dd></template></dl>
      </div>
      <PostEditor v-if="editing" :post="post" @done="editing = false" />
      <div v-else-if="!meta.form" class="body" :class="{ streaming: post.streaming }" v-html="html" @click="onBodyClick" />
      <!-- the reply that ends a team agent's turn: which harness answered and whose models it used, in small type -->
      <div v-if="post.turnUsage" class="mt-0.5 text-[12px] text-muted" data-testid="turn-usage">{{ turnUsageLine(post.turnUsage) }}</div>
      <!-- files sent with it (slice 10): an image shows, anything else is a chip to download -->
      <div v-if="meta.files?.length" class="mt-1.5 flex flex-wrap gap-1.5" data-testid="post-files">
        <template v-for="f in meta.files" :key="f.id">
          <a v-if="['image/png', 'image/jpeg', 'image/gif', 'image/webp'].includes(f.type)" :href="`/api/files/${f.id}`" target="_blank" rel="noopener" class="block overflow-hidden rounded-card border border-border" :data-file="f.name">
            <img :src="`/api/files/${f.id}`" :alt="f.name" class="block max-h-[220px] max-w-[min(360px,100%)] object-contain" loading="lazy" />
          </a>
          <a v-else :href="`/api/files/${f.id}`" :download="f.name" class="inline-flex max-w-full items-center gap-2 rounded-btn border border-border-strong px-2 py-1 text-[12.5px] text-text no-underline hover:bg-text/4" :data-file="f.name">
            <span class="grid size-6 shrink-0 place-items-center rounded-[6px] bg-accent-dim text-accent-text"><FileText :size="13" aria-hidden="true" /></span>
            <span class="grid min-w-0"><span class="truncate font-medium text-text">{{ f.name }}</span><span class="text-[11.5px] text-muted">{{ f.size < 1024 * 1024 ? `${Math.max(1, Math.round(f.size / 1024))} KB` : `${(f.size / 1024 / 1024).toFixed(1)} MB` }}</span></span>
          </a>
        </template>
      </div>
      <ReactionBar :post="post" :signals="agentAnswer" @react="react" />
      <!-- the refresh: a post's thread is one quiet line (its status in the same slot as in the channel list), tinted on hover -->
      <button v-if="!inThread && (post.hasThread || post.replyCount > 0)"
        class="-ml-1.5 mt-1 flex max-w-full cursor-pointer items-center gap-1.5 rounded-[6px] border-0 bg-transparent py-0.5 pr-2 pl-1 text-left text-[13px] text-muted transition-colors hover:bg-text/5" data-testid="thread-card"
        @click="emit('open-thread', post.id)">
        <Zap v-if="post.threadAutomation" :size="13" class="shrink-0 text-accent-text" :aria-label="`Started by ${post.threadAutomation.name}`" data-testid="thread-card-automation" />
        <ThreadDot :status="post.threadStatus" />
        <!-- the thread's title; when it is the outcome's, it is also the outcome beside "done" -->
        <span v-if="post.threadTitle" class="min-w-0 truncate font-medium text-text" :data-card-title="post.threadTitle"
          :data-testid="post.threadStatus?.state === 'done' && post.threadStatus.outcome === post.threadTitle ? 'thread-outcome' : 'thread-card-title'">{{ post.threadTitle }}</span>
        <span class="shrink-0 whitespace-nowrap text-accent-text">· {{ post.replyCount === 1 ? '1 reply' : `${post.replyCount} replies` }}</span>
        <span v-if="post.threadAgents?.length" class="shrink-0 truncate whitespace-nowrap max-sm:hidden">· {{ post.threadAgents.map(h => '@' + h).join(', ') }}</span>
        <ThreadStatusPill :status="post.threadStatus" plain class="shrink-0" />
      </button>
      <!-- the post's tools on hover: react, and reply in a thread when it has none yet -->
      <div class="absolute top-1 right-2 hidden items-center gap-1 group-hover:flex group-focus-within:flex has-[[data-state=open]]:flex" data-testid="post-tools">
        <Button v-if="mine && !editing" variant="outline" size="sm" class="h-7 w-7 px-0" aria-label="Edit" title="Edit" data-testid="post-edit" @click="editing = true"><Pencil :size="12" aria-hidden="true" /></Button>
        <DropdownMenu v-if="talkable">
          <DropdownMenuTrigger as-child>
            <Button variant="outline" size="sm" class="h-7 gap-1 px-2 text-[12px] max-sm:w-7 max-sm:px-0" aria-label="Talk privately" title="Talk privately with an agent about this" data-testid="post-talk-privately">
              <MessageSquareLock :size="12" aria-hidden="true" /><span class="max-sm:hidden">Talk privately</span></Button>
          </DropdownMenuTrigger>
          <DropdownMenuContent align="end" class="w-[290px]">
            <TalkPrivatelyPicker :about="{ threadId: post.threadId ?? post.id, postId: post.id, channelId: post.channelId }" :label="talkLabel" />
          </DropdownMenuContent>
        </DropdownMenu>
        <PostMenu v-if="reactable" :post="post" @said="toast" />
        <ReactionPicker :signals="agentAnswer" @pick="react">
          <Button variant="outline" size="sm" class="h-7 w-7 px-0" aria-label="Add a reaction" data-testid="post-react"><SmilePlus :size="13" aria-hidden="true" /></Button>
        </ReactionPicker>
        <Button v-if="!inThread && !post.hasThread && post.replyCount === 0" variant="outline" size="sm" class="h-7 gap-1 px-2 text-[12px]" @click="emit('open-thread', post.id)"><MessageSquare :size="12" aria-hidden="true" />Reply in thread</Button>
      </div>
      <EditHistory v-if="history" :post-id="post.id" :author="author?.displayName ?? 'Someone'" :channel="channelName" @close="history = false" />
    </div>
  </div>
  <PrivateLine v-for="l in lines" :key="l.id" :line="l" />
</template>
<style scoped>
/* an automation's line in a thread (the prototype's sysline): an accent rule on the left, a faint accent wash */
.formpost { margin-top: 4px; max-width: 520px; border: 1px solid var(--border); border-radius: var(--radius-card); background: var(--card-bg); padding: 8px 12px; }
.automation-line { display: flex; align-items: center; gap: 8px; padding: 6px 10px; font-size: 12.5px; color: var(--muted); border-left: 2px solid var(--accent);
  background: color-mix(in srgb, var(--accent) 6%, transparent); border-radius: 0 6px 6px 0; }
</style>
