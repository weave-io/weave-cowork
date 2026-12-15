<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { Check, ChevronRight, Ellipsis, Menu, MessagesSquare, RefreshCw, SkipForward, X, Zap } from 'lucide-vue-next'
import { get, post, ApiError } from '../../api'
import { store } from '../../store'
import { isPhone, navOpen } from '../../layout'
import { refusalLine, runOutcome, runPill, type RunEvent, type RunView } from '../../automations'
import { threadPath } from '../../threads'
import { formatTime } from '@/lib/format'
import { Button } from '@/components/ui/button'
import { Spinner } from '@/components/ui/spinner'
import { ErrorNote } from '@/components/ui/error-note'

// A run's page (the prototype's step 9): a run is a stream you can read. On the left, what started it, each step and what came of it, and how
// it ended; on the right, its stream's events, each a command a step sent or an event.
const props = defineProps<{ projectId: number; automationId: number; n: number }>()
const data = ref<{ automation: { id: number; name: string; state: string }; canManage: boolean; run: RunView; events: RunEvent[] } | null>(null)
const error = ref('')
async function load() {
  try { data.value = await get(`/projects/${props.projectId}/automations/${props.automationId}/runs/${props.n}`) }
  catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' }
}
onMounted(load)
watch(() => store.automationsVersion, load)
const run = computed(() => data.value?.run ?? null)
// an outgoing webhook's tries, from the run's stream; Try again (leads) sends the step once more
const tries = (k: number) => (data.value?.events ?? []).filter(e => (e.name === 'WebhookSent' || e.name === 'WebhookFailed') && e.k === k)
const retrying = ref(false)
async function tryAgain(k: number) {
  retrying.value = true
  try { await post(`/projects/${props.projectId}/automations/${props.automationId}/runs/${props.n}/steps/${k}/again`); await load() } catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' }
  retrying.value = false
}
const day = (at: number) => new Date(at).toLocaleDateString([], { weekday: 'short', day: 'numeric', month: 'short' })
const stream = computed(() => `run-${props.automationId}-${props.n}`)
const ended = computed(() => {
  const r = run.value
  if (!r) return null
  if (r.state === 'running') return { icon: Ellipsis, title: 'Running', text: 'Its next step is on its way.' }
  if (r.state === 'failed') return { icon: X, title: 'Stopped: a step failed', text: `${r.forName ?? 'Who answers'} and the project's leads were told in their Activity (one line, not a post).` }
  if (r.state === 'grouped') return { icon: MessagesSquare, title: `Joined run ${r.joined}`, text: `${runOutcome(r)}. Its post was added to run ${r.joined}'s thread, and its agents were told there.` }
  if (r.state === 'skipped') return { icon: SkipForward, title: 'Skipped', text: runOutcome(r).replace(/^Skipped: /, '') }
  return { icon: Check, title: `Done at ${formatTime(r.endedAt ?? r.startedAt)}`, text: 'Every step finished.' }
})
</script>

<template>
  <div class="flex min-h-0 min-w-0 flex-1 flex-col" data-testid="automation-run">
    <header class="flex h-[52px] shrink-0 items-center gap-2 border-b border-border px-3 sm:px-4">
      <Button v-if="isPhone" variant="toolbar-icon" size="toolbar-lg" aria-label="Open menu" @click="navOpen = true"><Menu :size="18" /></Button>
      <RouterLink :to="`/p/${projectId}/automations`" class="text-[13.5px] text-muted no-underline hover:text-text max-lg:hidden">Automations</RouterLink><ChevronRight :size="14" class="shrink-0 text-muted max-lg:hidden" aria-hidden="true" />
      <RouterLink :to="`/p/${projectId}/automations/${automationId}`" class="min-w-0 truncate text-[13.5px] text-muted no-underline hover:text-text max-md:hidden">{{ data?.automation.name }}</RouterLink><ChevronRight :size="14" class="shrink-0 text-muted max-md:hidden" aria-hidden="true" />
      <RouterLink :to="`/p/${projectId}/automations/${automationId}/runs`" class="text-[13.5px] text-muted no-underline hover:text-text max-sm:hidden">Runs</RouterLink><ChevronRight :size="14" class="shrink-0 text-muted max-sm:hidden" aria-hidden="true" />
      <Zap :size="15" class="shrink-0 text-muted" aria-hidden="true" /><h2 class="m-0 text-[14px] font-medium whitespace-nowrap">Run {{ n }}</h2>
      <span v-if="run" class="pill ml-auto" :class="run.state" data-testid="run-page-state">{{ runPill(run.state) }}</span>
    </header>
    <div class="thin-scrollbar min-h-0 flex-1 overflow-auto px-3 py-5 sm:px-6">
      <ErrorNote v-if="error" :message="error" />
      <Spinner v-else-if="!run || !data" />
      <div v-else class="mx-auto grid max-w-[1040px] gap-6 lg:grid-cols-[minmax(0,1fr)_340px]">
        <div class="min-w-0">
          <h1 class="m-0 text-[17px] font-semibold">Run {{ run.n }} · {{ day(run.startedAt) }} {{ formatTime(run.startedAt) }}</h1>
          <p class="mt-1 mb-4 text-[13.5px] text-muted">Version {{ run.version }} of the automation · ran for {{ run.forName ?? 'nobody' }} · asks went to {{ run.answers === 'leads' ? `the leads (${run.forName})` : run.forName }}</p>
          <ol class="tl">
            <li><span class="mk ok"><Zap :size="12" aria-hidden="true" /></span>
              <div class="h">{{ run.cause === 'schedule' ? 'Started by its schedule' : run.cause === 'webhook' ? 'Started by a delivery to its webhook' : `Started by a post in #${run.trigger?.channel ?? 'a channel'}` }}</div>
              <div class="d" data-testid="run-trigger"><template v-if="run.cause === 'post' || !run.cause">{{ run.trigger ? `${run.trigger.author}: “${run.trigger.excerpt ?? 'deleted'}”` : 'The post was deleted.' }}</template><template v-else>{{ day(run.startedAt) }} {{ formatTime(run.startedAt) }}</template><template v-if="run.key"> · key <code class="code">{{ run.key }}</code></template></div></li>
            <li v-for="s in run.steps" :key="s.k" :data-step="s.k"><span class="mk" :class="s.state === 'done' ? 'ok' : s.state === 'failed' ? 'bad' : ''"><Check v-if="s.state === 'done'" :size="12" /><X v-else-if="s.state === 'failed'" :size="12" /><Ellipsis v-else :size="12" /></span>
              <template v-if="s.kind === 'webhook'">
                <div class="h">{{ s.k }} · Send to a webhook <span v-if="s.state === 'failed'" class="pill failed">failed</span></div>
                <div v-for="t in tries(s.k)" :key="t.position" class="d font-mono text-[12px]" :class="t.name === 'WebhookFailed' ? 'text-error-text' : 'text-running-text'" data-testid="webhook-try">{{ formatTime(t.at) }} · {{ t.detail }}</div>
                <div v-if="s.state === 'failed'" class="mt-2 flex flex-wrap items-center gap-2">
                  <Button v-if="data.canManage" size="sm" :disabled="retrying" data-testid="try-again" @click="tryAgain(s.k)"><RefreshCw :size="13" />Try again</Button>
                  <span class="text-[12px] text-muted">Resends this step only, with the same <code class="code">webhook-id</code>, so it can't be sent twice.</span></div>
              </template>
              <template v-else-if="s.kind === 'approval'"><div class="h">{{ s.k }} · Asked {{ run.forName }} to approve</div><div class="d">{{ s.why ?? (s.state === 'waiting' ? 'waiting' : s.state) }}</div></template>
              <template v-else-if="s.kind === 'post'"><div class="h">{{ s.k }} · Posted</div></template>
              <template v-else>
              <div class="h">{{ s.k }} · {{ s.state === 'done' ? 'Gave work to' : s.state === 'failed' ? 'Couldn’t give work to' : 'Giving work to' }} {{ s.agent ?? 'an agent' }} <span v-if="s.state === 'failed'" class="pill failed">failed</span></div>
              <div class="d">
                <template v-if="s.state === 'failed'">{{ refusalLine(s.why, s.agent) }}</template>
                <template v-else-if="run.threadId">{{ s.agent }} took it in the thread <RouterLink :to="threadPath(run.trigger?.channelId ?? 0, run.threadId)" class="text-accent-text" data-testid="run-thread">“{{ run.trigger?.threadTitle ?? 'the thread' }}”</RouterLink> at {{ formatTime(s.at) }}</template>
              </div>
              </template></li>
            <li v-if="ended"><span class="mk" :class="run.state === 'failed' ? 'bad' : run.state === 'finished' ? 'ok' : ''"><component :is="ended.icon" :size="12" aria-hidden="true" /></span>
              <div class="h" data-testid="run-ended">{{ ended.title }}</div><div class="d">{{ ended.text }}</div></li>
          </ol>
        </div>
        <aside class="sec" data-testid="run-events">
          <h4>The run's events</h4>
          <p class="mono">stream {{ stream }}</p>
          <div v-for="e in data.events" :key="e.position" class="ev" :data-kind="e.kind">
            <span class="t">{{ formatTime(e.at) }}</span>
            <span class="min-w-0"><span class="chip" :class="e.kind">{{ e.name }}</span><span v-if="e.detail" class="block text-[12px] text-muted">{{ e.detail }}</span></span>
          </div>
          <div class="mt-3 flex gap-3 text-[12px] text-muted"><span class="inline-flex items-center gap-1"><i class="sw command" />command</span><span class="inline-flex items-center gap-1"><i class="sw event" />event</span></div>
          <p class="mt-2">Each command is decided by its own context, as if a person had sent it.</p>
        </aside>
      </div>
    </div>
  </div>
</template>

<style scoped>
.tl { list-style: none; margin: 0; padding: 0; }
.tl li { position: relative; padding: 0 0 18px 32px; }
.tl li::before { content: ""; position: absolute; left: 10px; top: 22px; bottom: 0; border-left: 1px solid var(--border); }
.tl li:last-child::before { display: none; }
.mk { position: absolute; left: 0; top: 1px; width: 21px; height: 21px; border-radius: 50%; display: grid; place-items: center; background: color-mix(in srgb, var(--text) 8%, transparent); color: var(--muted); }
.mk.ok { background: color-mix(in srgb, var(--running) 16%, transparent); color: var(--running-text); }
.mk.bad { background: color-mix(in srgb, var(--error) 16%, transparent); color: var(--error-text); }
.h { font-size: 14px; font-weight: 500; display: flex; gap: 8px; align-items: center; flex-wrap: wrap; }
.d { font-size: 13px; color: var(--muted); margin-top: 2px; }
.code { font-family: var(--font-mono-stack); font-size: 12px; padding: 0 4px; border-radius: 4px; background: var(--accent-dim); color: var(--accent-text); }
.sec { border: 1px solid var(--border); border-radius: var(--radius-card); padding: 12px 14px; background: var(--panel-bg); align-self: start; }
.sec h4 { margin: 0 0 4px; font-size: 13px; font-weight: 600; }
.sec p { margin: 0; color: var(--muted); font-size: 12.5px; }
.sec .mono { font-family: var(--font-mono-stack); font-size: 11.5px; margin-bottom: 8px; }
.ev { display: grid; grid-template-columns: 68px minmax(0, 1fr); gap: 4px; padding: 5px 0; font-size: 12.5px; }
.ev .t { color: var(--muted); font-variant-numeric: tabular-nums; }
.chip { font-family: var(--font-mono-stack); font-size: 11.5px; padding: 0 5px; border-radius: 4px; }
.chip.event { color: var(--idle-text); background: color-mix(in srgb, var(--idle) 16%, transparent); }
.chip.command { color: var(--complete-text); background: color-mix(in srgb, var(--complete) 16%, transparent); }
.sw { width: 9px; height: 9px; border-radius: 2px; display: inline-block; }
.sw.event { background: var(--idle); } .sw.command { background: var(--complete); }
.pill { display: inline-flex; padding: 0 7px; border-radius: 999px; font-size: 11.5px; font-weight: 500; line-height: 19px; }
.pill.finished { color: var(--complete-text); background: color-mix(in srgb, var(--complete) 14%, transparent); }
.pill.running { color: var(--running-text); background: color-mix(in srgb, var(--running) 14%, transparent); }
.pill.failed { color: var(--error-text); background: color-mix(in srgb, var(--error) 14%, transparent); }
.pill.skipped { color: var(--muted); background: color-mix(in srgb, var(--text) 8%, transparent); }
.pill.grouped { color: var(--accent-text); background: var(--accent-dim); }
</style>
