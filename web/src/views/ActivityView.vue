<script setup lang="ts">
import { refusalLine, type ApprovalMeta } from '../automations'
import { computed, onMounted, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { Bell, Brain, Menu, Check, Zap } from 'lucide-vue-next'
import { get, post as postApi } from '../api'
import { dueLabel, presets, reminderDone, moveReminder, dropScheduled, type ScheduledMessage } from '../later'
import { store, memberById, loadUnread, channelLabel, authorById } from '../store'
import { isPhone, navOpen } from '../layout'
import type { FixRequest } from '../refusals'
import { runnerToUpdateLine, type RunnerToUpdate } from '../memory'
import type { Reaction } from '../types'
import { Button } from '@/components/ui/button'
import { EmptyState } from '@/components/ui/empty-state'
import { RelativeTime } from '@/components/ui/relative-time'
import MemberAvatar from '../components/MemberAvatar.vue'
import AgentBadge from '../components/AgentBadge.vue'
import RequestCard from '../components/RequestCard.vue'
import EmojiGlyph from '../components/EmojiGlyph.vue'

// Activity (everyday conversation, slice 4): one list instead of the Mentions dialog. What needs you comes first (asks you answer, requests
// only you can do), then what waits on others, then mentions, replies in your threads and reactions to your posts. Reactions never count in
// the badge.
interface Mention { postId: number; channelId: number; channelName: string; threadId: number | null; authorId: number; excerpt: string; at: number; unread: boolean }
interface Ask { postId: number; threadId: number | null; channelId: number; channelName: string; agentId: number; title: string; at: number; threadTitle: string | null; options: { id: string; name: string; kind: string }[] | null }
interface Reply { threadId: number; channelId: number; channelName: string; threadTitle: string | null; unread: number; authorId: number; excerpt: string; at: number; postId: number }
interface Reacted { postId: number; channelId: number; threadId: number | null; channelName: string; excerpt: string; at: number; reactions: Reaction[] }
interface Due { id: string; postId: number; channelId: number; channelName: string; threadId: number | null; authorId: number; excerpt: string; dueAt: number; setBy: number; note: string | null }
interface Waiting { id: number; postId: number; channelId: number; channelName: string; agentId: number; asked: string; at: number }
/** An automation's run that failed this week (Automations): one line for who answered for it and the project's leads. */
interface FailedRun { automationId: number; n: number; projectId: number; name: string; at: number; forName: string | null; step: { k: number; agent: string | null } | null; why: string | null }
type Filter = 'all' | 'needs' | 'mentions' | 'replies' | 'reactions'

const router = useRouter()
const filter = ref<Filter>('all')
const due = ref<Due[]>([]), dueDone = ref<Record<string, string>>({}), notSent = ref<ScheduledMessage[]>([])
const mentions = ref<Mention[]>([]), requests = ref<FixRequest[]>([]), asks = ref<Ask[]>([]), replies = ref<Reply[]>([]), reacted = ref<Reacted[]>([]), waiting = ref<Waiting[]>([])
const done = ref<{ request: FixRequest; text: string }[]>([])
const failedRuns = ref<FailedRun[]>([])
const runnersToUpdate = ref<RunnerToUpdate[]>([])
const paused = ref<{ automationId: number; projectId: number; name: string; why: string | null; at: number | null }[]>([])
/** An automation's approval waiting for this person (Automations): answered here, like an ask. */
interface Approval { postId: number; threadId: number | null; channelId: number; channelName: string; question: string; at: number; threadTitle: string | null; approval: ApprovalMeta }
const approvals = ref<Approval[]>([]), approvalDone = ref<Record<number, string>>({})
async function answerApproval(a: Approval, yes: boolean) {
  try { await postApi(`/approvals/${a.postId}/answer`, { answer: yes ? 'yes' : 'no' }); approvalDone.value = { ...approvalDone.value, [a.postId]: yes ? a.approval.yes : a.approval.no }; loadUnread() } catch { /* stays */ }
}
const answered = ref<Record<number, string>>({})
const loaded = ref(false)
async function load() {
  const [m, r, a] = await Promise.all([get<Mention[]>('/mentions'), get<FixRequest[]>('/requests'), get<{ asks: Ask[]; replies: Reply[]; reactions: Reacted[]; waiting: Waiting[]; reminders: Due[]; notSent: ScheduledMessage[]; failedRuns?: FailedRun[]; approvals?: Approval[]; pausedAutomations?: { automationId: number; projectId: number; name: string; why: string | null; at: number | null }[]; runnersToUpdate?: RunnerToUpdate[] }>('/activity')])
  mentions.value = m; requests.value = r.filter(x => !done.value.some(d => d.request.id === x.id))
  asks.value = a.asks; due.value = a.reminders; notSent.value = a.notSent; replies.value = a.replies; reacted.value = a.reactions; waiting.value = a.waiting; failedRuns.value = a.failedRuns ?? []; paused.value = a.pausedAutomations ?? []; runnersToUpdate.value = a.runnersToUpdate ?? []; approvals.value = a.approvals ?? []; loaded.value = true
}
onMounted(load)
watch(() => [store.viewsVersion, store.unread.reminders], load)    // a reminder coming due is the clock, not an event: the count says so

const needsCount = computed(() => asks.value.filter(a => !answered.value[a.postId]).length + approvals.value.filter(a => !approvalDone.value[a.postId]).length + requests.value.length + due.value.filter(d => !dueDone.value[d.id]).length + notSent.value.length)
const counts = computed(() => ({ needs: needsCount.value, mentions: mentions.value.filter(m => m.unread).length, replies: replies.value.length, reactions: 0 }))
const show = (f: Filter) => filter.value === 'all' || filter.value === f
const empty = computed(() => loaded.value && (
  filter.value === 'all' ? !asks.value.length && !approvals.value.length && !due.value.length && !notSent.value.length && !requests.value.length && !done.value.length && !waiting.value.length && !failedRuns.value.length && !paused.value.length && !runnersToUpdate.value.length && !mentions.value.length && !replies.value.length && !reacted.value.length
  : filter.value === 'needs' ? !asks.value.length && !approvals.value.length && !due.value.length && !notSent.value.length && !requests.value.length && !done.value.length && !waiting.value.length && !failedRuns.value.length && !paused.value.length && !runnersToUpdate.value.length
  : filter.value === 'mentions' ? !mentions.value.length : filter.value === 'replies' ? !replies.value.length : !reacted.value.length))
const emptyText = computed(() => ({ all: 'Asks, requests, mentions, replies in your threads and reactions to your posts show here.', needs: 'Asks you answer and requests only you can do show here.',
  mentions: 'When someone writes @you, it shows here.', replies: 'Replies in threads you started or wrote in show here.', reactions: 'Reactions to your posts show here.' }[filter.value]))

function go(x: { channelId: number | null; threadId: number | null; postId?: number | null }) {
  if (x.channelId == null) return
  router.push({ path: x.threadId ? `/c/${x.channelId}/t/${x.threadId}` : `/c/${x.channelId}`, query: x.postId ? { post: String(x.postId) } : {} })
}
async function settle(d: Due, p: Promise<unknown>, label: string) { try { await p; dueDone.value = { ...dueDone.value, [d.id]: label }; loadUnread() } catch { /* stays */ } }
async function answer(a: Ask, optionId: string | null, label: string) {
  try { await postApi(`/posts/${a.postId}/answer`, { optionId }); answered.value = { ...answered.value, [a.postId]: label }; loadUnread() } catch { /* the card stays; try again */ }
}
function fixed(id: number, text: string) {
  const r = requests.value.find(x => x.id === id)
  if (r) done.value.push({ request: r, text })
  requests.value = requests.value.filter(x => x.id !== id); loadUnread()
}
function dismissed(id: number) { requests.value = requests.value.filter(x => x.id !== id); loadUnread() }
const who = (ids: number[]) => ids.map(id => memberById(id)?.displayName ?? 'Someone')
const reactedBy = (r: Reacted) => { const names = [...new Set(r.reactions.flatMap(x => x.memberIds))].map(id => memberById(id)?.displayName ?? 'Someone'); return names.length <= 1 ? names.join('') : `${names.slice(0, -1).join(', ')} and ${names[names.length - 1]}` }
const filters: { id: Filter; label: string }[] = [{ id: 'all', label: 'All' }, { id: 'needs', label: 'Needs you' }, { id: 'mentions', label: 'Mentions' }, { id: 'replies', label: 'Replies' }, { id: 'reactions', label: 'Reactions' }]
</script>
<template>
  <main class="flex min-h-0 min-w-0 flex-1 flex-col" data-testid="activity-view">
    <header class="flex h-12 shrink-0 items-center gap-2.5 border-b border-border px-3 sm:px-4">
      <Button v-if="isPhone" variant="toolbar-icon" size="toolbar-lg" aria-label="Open menu" data-testid="phone-menu" @click="navOpen = true"><Menu :size="18" /></Button>
      <h2 class="m-0 flex items-center gap-1.5 text-[14px] font-medium whitespace-nowrap"><Bell :size="16" class="text-muted" aria-hidden="true" />Activity</h2>
      <span v-if="!isPhone" class="truncate text-[13px] text-muted">Everything that needs you or mentions you, in one list</span>
    </header>
    <div class="thin-scrollbar min-h-0 flex-1 overflow-auto">
      <div class="mx-auto max-w-[820px] px-3 pt-3.5 pb-6 sm:px-[18px]">
        <div class="mb-3 flex flex-wrap gap-1.5" role="tablist" aria-label="Show">
          <button v-for="f in filters" :key="f.id" type="button" role="tab" :aria-selected="filter === f.id" :data-filter="f.id"
            class="inline-flex h-[26px] cursor-pointer items-center gap-1.5 rounded-full border px-2.5 text-[12.5px] transition-colors"
            :class="filter === f.id ? 'border-accent/40 bg-accent-dim text-text' : 'border-border-strong bg-transparent text-muted hover:text-text'" @click="filter = f.id">
            {{ f.label }}<span v-if="f.id !== 'all' && f.id !== 'reactions' && counts[f.id]" class="text-[11px]" :class="filter === f.id ? 'text-accent-text' : 'text-muted'">{{ counts[f.id] }}</span>
          </button>
        </div>

        <!-- needs you: asks you answer, requests only you can do -->
        <section v-if="show('needs') && (asks.length || approvals.length || due.length || notSent.length || requests.length || done.length)" data-testid="needs-you">
          <h3 class="m-0 flex items-center gap-2 px-1 pt-1 pb-1.5 text-[12.5px] font-medium text-muted">Needs you
            <span v-if="needsCount" class="rounded-full bg-text/8 px-1.5 text-[11px]">{{ needsCount }}</span></h3>
          <div v-for="a in asks" :key="a.postId" class="mb-2 grid gap-1.5 rounded-card border px-3 py-2.5" style="border-color: color-mix(in srgb, var(--idle) 40%, var(--border)); background: color-mix(in srgb, var(--idle) 6%, transparent)" data-testid="activity-ask">
            <div class="flex flex-wrap items-center gap-1.5 text-[13px]">
              <span class="rounded-[4px] px-1.5 text-[11px] leading-[18px] font-semibold text-idle-text" style="background: color-mix(in srgb, var(--idle) 14%, transparent)">Ask</span>
              <MemberAvatar :member="memberById(a.agentId)" size="xs" /><b class="font-semibold">{{ memberById(a.agentId)?.displayName }}</b>
              <span class="min-w-0 truncate text-muted">in {{ channelLabel(a.channelId, a.channelName) }}<template v-if="a.threadTitle"> · {{ a.threadTitle }}</template></span>
              <span class="ml-auto shrink-0 text-xs text-muted"><RelativeTime :at="a.at" compact /></span>
            </div>
            <div class="text-[13.5px] break-words">{{ a.title }}</div>
            <div class="flex flex-wrap items-center gap-1.5">
              <template v-if="answered[a.postId]"><span class="inline-flex items-center gap-1 text-[12.5px] text-running-text"><Check :size="13" aria-hidden="true" />{{ answered[a.postId] }}</span></template>
              <template v-else-if="a.options">
                <Button v-for="o in a.options.filter(o => o.kind.startsWith('allow'))" :key="o.id" size="sm" :variant="o.kind === 'allow_always' ? 'outline' : 'default'" :data-answer="o.id" @click="answer(a, o.id, o.name)">{{ o.name }}</Button>
                <Button size="sm" variant="ghost" data-answer="deny" @click="answer(a, a.options.find(o => o.kind.startsWith('reject'))?.id ?? null, 'Denied')">Deny</Button>
              </template>
              <Button size="sm" variant="ghost" @click="go(a)">Open the thread</Button>
            </div>
          </div>
          <div v-for="a in approvals" :key="a.postId" class="mb-2 grid gap-1.5 rounded-card border px-3 py-2.5" style="border-color: color-mix(in srgb, var(--idle) 40%, var(--border)); background: color-mix(in srgb, var(--idle) 6%, transparent)" data-testid="activity-approval">
            <div class="flex flex-wrap items-center gap-1.5 text-[13px]">
              <span class="rounded-[4px] px-1.5 text-[11px] leading-[18px] font-semibold text-idle-text" style="background: color-mix(in srgb, var(--idle) 14%, transparent)">Approval</span>
              <span class="grid size-5 place-items-center rounded-[6px] bg-accent text-white"><Zap :size="11" aria-hidden="true" /></span><b class="font-semibold">{{ a.approval.name }}</b>
              <span class="min-w-0 truncate text-muted">in {{ channelLabel(a.channelId, a.channelName) }}<template v-if="a.threadTitle"> · {{ a.threadTitle }}</template></span>
              <span class="ml-auto shrink-0 text-xs text-muted"><RelativeTime :at="a.at" compact /></span>
            </div>
            <div class="text-[13.5px] break-words">{{ a.question }}</div>
            <div class="flex flex-wrap items-center gap-1.5">
              <span v-if="approvalDone[a.postId]" class="inline-flex items-center gap-1 text-[12.5px] text-running-text"><Check :size="13" aria-hidden="true" />{{ approvalDone[a.postId] }}</span>
              <template v-else><Button size="sm" data-answer="yes" @click="answerApproval(a, true)">{{ a.approval.yes }}</Button><Button size="sm" variant="outline" data-answer="no" @click="answerApproval(a, false)">{{ a.approval.no }}</Button></template>
              <Button size="sm" variant="ghost" @click="go(a)">Open the thread</Button>
            </div>
          </div>
          <div v-for="d in due" :key="d.id" class="mb-2 grid gap-1.5 rounded-card border border-border px-3 py-2.5" data-testid="activity-reminder">
            <div class="flex flex-wrap items-center gap-1.5 text-[13px]">
              <span class="rounded-[4px] px-1.5 text-[11px] leading-[18px] font-semibold text-complete-text" style="background: color-mix(in srgb, var(--complete) 14%, transparent)">Reminder</span>
              <MemberAvatar :member="authorById(d.authorId)" size="xs" /><b class="shrink-0 font-semibold whitespace-nowrap">{{ authorById(d.authorId)?.displayName }}</b>
              <span class="min-w-0 truncate text-muted">in {{ channelLabel(d.channelId, d.channelName) }} · due {{ dueLabel(d.dueAt, new Date()) }}{{ d.setBy !== store.meId ? ` · set by ${memberById(d.setBy)?.displayName ?? 'an agent'}` : '' }}</span>
            </div>
            <div v-if="d.note" class="text-[13.5px]">{{ d.note }}</div>
            <div class="text-[13.5px] break-words text-muted">{{ d.excerpt }}</div>
            <div class="flex flex-wrap items-center gap-1.5">
              <span v-if="dueDone[d.id]" class="inline-flex items-center gap-1 text-[12.5px] text-running-text"><Check :size="13" aria-hidden="true" />{{ dueDone[d.id] }}</span>
              <template v-else>
                <Button size="sm" variant="outline" data-testid="activity-reminder-done" @click="settle(d, reminderDone(d.id), 'Done')">Done</Button>
                <Button size="sm" variant="ghost" @click="settle(d, moveReminder(d.id, presets(new Date())[0].at), 'Snoozed for an hour')">Snooze an hour</Button>
                <Button size="sm" variant="ghost" @click="go({ channelId: d.channelId, threadId: d.threadId, postId: d.postId })">Open</Button>
              </template>
            </div>
          </div>
          <div v-for="m in notSent" :key="m.id" class="mb-2 grid gap-1.5 rounded-card border px-3 py-2.5" style="border-color: color-mix(in srgb, var(--error) 30%, var(--border))" data-testid="activity-not-sent">
            <div class="flex flex-wrap items-center gap-1.5 text-[13px]">
              <span class="rounded-[4px] px-1.5 text-[11px] leading-[18px] font-semibold text-error-text" style="background: color-mix(in srgb, var(--error) 14%, transparent)">Not sent</span>
              <b class="font-semibold">Your scheduled message to {{ channelLabel(m.channelId, m.channelName) }}</b>
            </div>
            <div class="text-[13.5px] break-words whitespace-pre-wrap text-muted">{{ m.body }}</div>
            <div class="text-[12.5px] text-error-text">It wasn't sent: {{ m.why }}.</div>
            <div><Button size="sm" variant="ghost" @click="dropScheduled(m.id).then(() => { notSent = notSent.filter(x => x.id !== m.id); loadUnread() })">Dismiss</Button></div>
          </div>
          <RequestCard v-for="r in requests" :key="r.id" :request="r" @done="fixed" @dismissed="dismissed" @open="go" />
          <div v-for="d in done" :key="d.request.id" class="mb-2 grid gap-1 rounded-card border border-border px-3 py-2.5" data-testid="request-done">
            <div class="flex items-center gap-2 text-[13px]"><MemberAvatar :member="memberById(d.request.askerId)" size="sm" /><b class="font-semibold">{{ memberById(d.request.askerId)?.displayName }}</b>
              <span v-if="d.request.channelName" class="text-muted">in {{ channelLabel(d.request.channelId, d.request.channelName) }}</span></div>
            <div class="flex items-center gap-1.5 text-[13px] text-running-text"><Check :size="14" aria-hidden="true" />Done<span class="text-muted">· {{ d.text }}</span></div>
          </div>
        </section>

        <!-- Automations: a run that failed this week, one line each, for who answered for it and the project's leads (a view, not a post) -->
        <section v-if="show('needs') && (failedRuns.length || paused.length)" data-testid="failed-runs">
          <h3 class="m-0 px-1 pt-2 pb-1.5 text-[12.5px] font-medium text-muted">Automations</h3>
          <button v-for="p in paused" :key="`p${p.automationId}`" type="button" class="flex w-full items-center gap-2.5 rounded-btn border-0 bg-transparent px-1 py-2 text-left text-text hover:bg-text/5" data-testid="paused-automation" @click="router.push(`/p/${p.projectId}/automations/${p.automationId}`)">
            <span class="grid size-[26px] shrink-0 place-items-center rounded-btn bg-accent text-white"><Zap :size="13" aria-hidden="true" /></span>
            <span class="min-w-0 flex-1 truncate text-[13.5px]"><b class="font-medium">{{ p.name }}</b> <span class="text-idle-text">is paused</span><span class="text-muted"> · {{ p.why }}</span></span>
            <span v-if="p.at" class="shrink-0 text-xs text-muted"><RelativeTime :at="p.at" compact /></span>
          </button>
          <button v-for="f in failedRuns" :key="`${f.automationId}-${f.n}`" type="button" class="flex w-full items-center gap-2.5 rounded-btn border-0 bg-transparent px-1 py-2 text-left text-text hover:bg-text/5" data-testid="failed-run" @click="router.push(`/p/${f.projectId}/automations/${f.automationId}/runs/${f.n}`)">
            <span class="grid size-[26px] shrink-0 place-items-center rounded-btn bg-accent text-white"><Zap :size="13" aria-hidden="true" /></span>
            <span class="min-w-0 flex-1 truncate text-[13.5px]"><b class="font-medium">{{ f.name }}</b> <span class="text-error-text">run {{ f.n }} failed</span><span class="text-muted"> · step {{ f.step?.k ?? '?' }}: {{ refusalLine(f.why, f.step?.agent ?? null) }}</span></span>
            <span class="shrink-0 text-xs text-muted"><RelativeTime :at="f.at" compact /></span>
          </button>
        </section>

        <!-- memory: a runner (or a sandbox image) from before memory starts harness sessions without it (a view, not a post) -->
        <section v-if="show('needs') && runnersToUpdate.length" data-testid="runners-to-update">
          <h3 class="m-0 px-1 pt-2 pb-1.5 text-[12.5px] font-medium text-muted">Runners to update</h3>
          <div v-for="r in runnersToUpdate" :key="`${r.agentId}-${r.sandbox}`" class="flex items-start gap-2.5 px-1 py-2" data-testid="runner-to-update" :data-agent="r.agentId">
            <MemberAvatar :member="memberById(r.agentId)" size="sm" />
            <span class="min-w-0 flex-1 text-[13.5px]"><Brain :size="13" class="mr-1 inline align-[-2px] text-idle" aria-hidden="true" />{{ runnerToUpdateLine(r) }}</span>
          </div>
        </section>

        <!-- waiting on others: an agent didn't take your mention, and whoever can fix it has been asked -->
        <section v-if="show('needs') && waiting.length" data-testid="waiting-on-others">
          <h3 class="m-0 px-1 pt-2 pb-1.5 text-[12.5px] font-medium text-muted">Waiting on others</h3>
          <button v-for="w in waiting" :key="w.id" type="button" class="flex w-full items-start gap-2.5 rounded-btn border-0 bg-transparent px-1 py-2 text-left text-text hover:bg-text/5" @click="go({ channelId: w.channelId, threadId: null, postId: w.postId })">
            <MemberAvatar :member="memberById(w.agentId)" size="sm" />
            <span class="min-w-0 flex-1 text-[13.5px] text-muted">{{ w.asked }} <span class="text-[12.5px]">· {{ channelLabel(w.channelId, w.channelName) }}</span></span>
          </button>
        </section>

        <h3 v-if="filter === 'all' && (mentions.length || replies.length || reacted.length) && (asks.length || due.length || notSent.length || requests.length || waiting.length || done.length)" class="m-0 px-1 pt-3 pb-1 text-[12.5px] font-medium text-muted">Everything else</h3>

        <ul v-if="show('mentions') && mentions.length" class="m-0 list-none p-0" data-testid="mentions-list">
          <li v-for="m in mentions" :key="m.postId">
            <button type="button" class="flex w-full items-start gap-2.5 rounded-btn border-0 bg-transparent px-1 py-2 text-left text-text transition-colors hover:bg-text/5" :data-unread="m.unread" data-testid="mention" @click="go(m)">
              <i class="mt-2 size-2 shrink-0 rounded-full" :class="m.unread ? 'bg-accent' : 'bg-transparent'" :aria-label="m.unread ? 'Unread' : undefined" />
              <MemberAvatar :member="authorById(m.authorId)" size="sm" />
              <span class="min-w-0 flex-1">
                <span class="flex items-center gap-1.5 text-[13px]"><b class="shrink-0 font-semibold whitespace-nowrap">{{ authorById(m.authorId)?.displayName }}</b><AgentBadge v-if="authorById(m.authorId)?.kind === 'agent'" />
                  <span class="truncate text-muted">mentioned you in {{ channelLabel(m.channelId, m.channelName) }}{{ m.threadId ? ' · thread' : '' }}</span><span class="ml-auto shrink-0 text-xs text-muted"><RelativeTime :at="m.at" compact /></span></span>
                <span class="mt-0.5 block text-[13.5px] break-words" :class="m.unread ? 'text-text' : 'text-muted'">{{ m.excerpt }}</span>
              </span>
            </button>
          </li>
        </ul>

        <ul v-if="show('replies') && replies.length" class="m-0 list-none p-0" data-testid="replies-list">
          <li v-for="r in replies" :key="r.threadId">
            <button type="button" class="flex w-full items-start gap-2.5 rounded-btn border-0 bg-transparent px-1 py-2 text-left text-text transition-colors hover:bg-text/5" data-testid="activity-reply" @click="go(r)">
              <i class="mt-2 size-2 shrink-0 rounded-full bg-accent" aria-label="Unread" />
              <MemberAvatar :member="authorById(r.authorId)" size="sm" />
              <span class="min-w-0 flex-1">
                <span class="flex items-center gap-1.5 text-[13px]"><b class="shrink-0 font-semibold whitespace-nowrap">{{ authorById(r.authorId)?.displayName }}</b><AgentBadge v-if="authorById(r.authorId)?.kind === 'agent'" />
                  <span class="truncate text-muted">replied in {{ r.threadTitle ?? 'a thread' }}</span><span v-if="r.unread > 1" class="shrink-0 rounded-full bg-text/8 px-1.5 text-[11px] text-muted">{{ r.unread }} new</span><span class="ml-auto shrink-0 text-xs text-muted"><RelativeTime :at="r.at" compact /></span></span>
                <span class="mt-0.5 block text-[13.5px] break-words">{{ r.excerpt }}</span>
              </span>
            </button>
          </li>
        </ul>

        <ul v-if="show('reactions') && reacted.length" class="m-0 list-none p-0" data-testid="reactions-list">
          <li v-for="x in reacted" :key="x.postId">
            <button type="button" class="flex w-full items-start gap-2.5 rounded-btn border-0 bg-transparent px-1 py-2 text-left text-text transition-colors hover:bg-text/5" data-testid="activity-reaction" @click="go(x)">
              <i class="mt-2 size-2 shrink-0" />
              <span class="grid size-[26px] shrink-0 place-items-center text-[15px]" aria-hidden="true"><EmojiGlyph v-if="x.reactions[0]" :emoji="x.reactions[0].emoji" /></span>
              <span class="min-w-0 flex-1">
                <span class="flex items-center gap-1.5 text-[13px]"><b class="truncate font-semibold">{{ reactedBy(x) }}</b>
                  <span class="shrink-0 text-muted">reacted in {{ channelLabel(x.channelId, x.channelName) }}</span><span class="ml-auto shrink-0 text-xs text-muted"><RelativeTime :at="x.at" compact /></span></span>
                <span class="mt-0.5 block text-[13px] break-words text-muted"><span v-for="r in x.reactions" :key="r.emoji" class="mr-1.5" :title="who(r.memberIds).join(', ')"><EmojiGlyph :emoji="r.emoji" :size="14" /> {{ r.memberIds.length }}</span>· {{ x.excerpt }}</span>
              </span>
            </button>
          </li>
        </ul>

        <EmptyState v-if="empty" :icon="Bell" title="Nothing here" :description="emptyText" />
      </div>
    </div>
  </main>
</template>
