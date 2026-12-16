<script setup lang="ts">
import { computed, ref } from 'vue'
import { Check, X, Clock, Circle, TriangleAlert, RotateCw, ChevronRight } from 'lucide-vue-next'
import type { Post, SandboxStep } from '../types'
import { memberById } from '../store'
import { post as postApi, ApiError } from '../api'
import { formatTime } from '@/lib/format'
import { Spinner } from '@/components/ui/spinner'
import { Button } from '@/components/ui/button'
import { stoppedFooter } from '../sandbox-stopped'
import { keptWorkLost, keptWorkWaits } from '../sandbox-continued'

// A team agent's sandbox starting for a thread (step 4 of mockups/cowork/projects.html): the pool picked, the sandbox started, the
// workspace ready, the harness starting. The server writes the rows as the pool reports; the card says when it stopped and why. Brief 1.1
// (mockups/cowork/pool-offline.html): a resume waiting for its pool while that pool is offline, the pool back, a sandbox that can't come back
// (its pool was removed, with Start afresh), and a resume that found its workspace gone. Thread archive: a continuing thread's new sandbox
// waiting for the offline pool with the archived thread's kept workspace (continues), or starting elsewhere because that pool was removed (keptLost).
const props = defineProps<{ post: Post }>()
const meta = computed(() => props.post.meta ?? {})
const steps = computed<SandboxStep[]>(() => meta.value.steps ?? [])
const asker = computed(() => memberById(meta.value.askedBy ?? 0))
const handle = computed(() => memberById(meta.value.agentId ?? 0)?.handle ?? 'the agent')
const parts = (t: string) => t.split('`').map((text, i) => ({ text, code: i % 2 === 1 }))
const idle = (s: number | undefined) => s == null ? 'a while' : s >= 60 && s % 60 === 0 ? `${s / 60} minute${s === 60 ? '' : 's'}` : `${s} seconds`
const secs = (s: number) => s >= 60 ? `${Math.round(s / 60)} min` : `${s.toFixed(1)} s`
const paused = computed(() => meta.value.why === 'paused' ? memberById(meta.value.by ?? 0)?.displayName ?? 'A lead' : null)
/** waiting for its pool, which is offline (until the pool is back and places it) */
const offline = computed(() => meta.value.state === 'waiting' && meta.value.offline && !meta.value.offline.backAt)
/** a continuing thread's sandbox whose archived thread's workspace went with a removed pool: while it waits, starts and runs */
const keptLost = computed<string | null>(() => meta.value.keptLost && ['waiting', 'starting', 'running'].includes(meta.value.state) ? meta.value.keptLost : null)
const tone = computed(() => meta.value.state === 'lost' ? 'lost' : offline.value || keptLost.value || (meta.value.fresh && meta.value.state === 'running') ? 'warn' : '')
const footerTone = computed(() => meta.value.state === 'failed' || (meta.value.state === 'lost' && !meta.value.afreshBy) ? 'text-error-text'
  : (meta.value.fresh || keptLost.value) && meta.value.state === 'running' ? 'text-idle-text' : 'text-muted')
const footer = computed(() => {
  const m = meta.value, pool = m.offline?.pool ?? m.pool ?? 'its pool'
  switch (m.state) {
    case 'waiting':
      if (keptLost.value) return keptWorkLost(keptLost.value, handle.value, 'waiting')
      if (offline.value && m.continues) return `Offline since ${formatTime(m.offline.since)}. ${keptWorkWaits(pool, handle.value)}`
      if (offline.value) return `Offline since ${formatTime(m.offline.since)}. The sandbox’s workspace is on ${pool}, so ${handle.value} picks up where it was when ${pool} is back. Replies sent now wait in order.`
      return 'The message goes in as soon as the harness is ready. Replies sent now wait in order.'
    case 'starting': case 'resuming':
      if (keptLost.value) return keptWorkLost(keptLost.value, handle.value, 'waiting')
      return 'The message goes in as soon as the harness is ready. Replies sent now wait in order.'
    case 'running':
      if (keptLost.value) return keptWorkLost(keptLost.value, handle.value, 'running')
      if (m.fresh) return `Started afresh: ${handle.value} can read this thread but won’t remember working on it, and anything it hadn’t pushed is gone.`
      return m.offline?.backAt ? `${pool} was offline from ${formatTime(m.offline.since)} to ${formatTime(m.offline.backAt)}.` : ''
    case 'suspending':
      if (m.why === 'done') return stoppedFooter('suspending')
      return paused.value ? `Stopping: ${paused.value} paused the project's agents.` : `Stopping: nothing happened for ${idle(m.idleSeconds)}.`
    case 'suspended':
      if (m.why === 'done') return stoppedFooter('suspended')
      if (m.why === 'offline') return `Stopped when ${m.pool ?? 'its pool'} went offline. Its workspace is kept, so the next message picks up where it left off.`
      return paused.value ? `Stopped: ${paused.value} paused the project's agents. Its volume is kept, so it picks up where it left off when they're resumed.`
        : `Stopped after ${idle(m.idleSeconds)} idle. Its volume is kept, so the next message picks up where it left off.`
    case 'deleted': return 'The thread is done: its sandbox and its volume were deleted.'
    case 'failed': return m.reason ? `It couldn't start: ${m.reason}` : "It couldn't start."
    case 'lost':
      if (m.afreshBy) return `${memberById(m.afreshBy)?.displayName ?? 'Someone'} started afresh.`
      return `Its workspace was on ${pool}: ${m.branch ? `\`${m.branch}\` and ` : ''}${handle.value}’s harness session went with it. Starting afresh makes a new sandbox on another pool; ${handle.value} can read this thread but won’t remember working on it.`
    default: return ''
  }
})
// the refresh: a sandbox that started cleanly folds to one line ("Sandbox ready on pool-01 · 1.2 s") that opens to its rows
const ready = computed(() => meta.value.state === 'running' && !footer.value && steps.value.length > 0 && steps.value.every(s => s.state === 'done'))
const readyLine = computed(() => `Sandbox ${meta.value.resume ? 'resumed' : 'ready'}${meta.value.pool ? ` on ${meta.value.pool}` : ''}`)
const readyIn = computed(() => { const t = Math.max(0, ...steps.value.map(s => s.secs ?? 0)); return t ? ` · ${secs(t)}` : '' })
const open = ref(false)
const starting = ref(false), error = ref('')
async function startAfresh() {
  starting.value = true; error.value = ''
  try { await postApi(`/sandboxes/${meta.value.sandboxId}/afresh`, {}) }
  catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' }
  finally { starting.value = false }
}
</script>
<template>
  <div class="my-1.5 ml-[54px] max-w-[560px] max-sm:ml-0" data-testid="sandbox-card" :data-state="meta.state" :data-resume="meta.resume ? 'true' : 'false'" :data-offline="offline ? 'true' : undefined" :data-kept-lost="keptLost ? 'true' : undefined" :data-continues="meta.continues ? 'true' : undefined" :data-folded="ready && !open ? 'true' : undefined">
    <button v-if="ready" type="button" class="flex max-w-full cursor-pointer items-center gap-1.5 rounded-[6px] border-0 bg-transparent py-0.5 pr-1.5 pl-0 text-left text-[13px] text-muted transition-colors hover:text-text"
      :aria-expanded="open" data-testid="sandbox-ready" @click="open = !open">
      <ChevronRight :size="14" class="shrink-0 transition-transform" :class="open && 'rotate-90'" aria-hidden="true" />
      <Check :size="14" class="shrink-0 text-running-text" aria-hidden="true" /><span class="min-w-0 truncate">{{ readyLine }}{{ readyIn }}</span>
    </button>
    <div v-show="!ready || open" class="grid grid-cols-[minmax(0,1fr)] gap-[7px] rounded-card border bg-card-bg px-3 py-2.5 text-[13px]"
      :class="tone === 'lost' ? 'border-error/45' : tone === 'warn' ? 'border-idle/45' : 'border-border'" :aria-label="meta.resume ? 'Resuming the sandbox' : 'Starting the sandbox'">
      <div v-for="s in steps" :key="s.key" class="flex items-center gap-[9px]" :data-step="s.key" :data-step-state="s.state">
        <Check v-if="s.state === 'done'" :size="14" class="shrink-0 text-running-text" aria-label="Done" />
        <Spinner v-else-if="s.state === 'running'" size="xs" class="shrink-0" />
        <Clock v-else-if="s.state === 'waiting'" :size="14" class="pulse shrink-0 text-idle-text" aria-label="Waiting" />
        <X v-else-if="s.state === 'failed'" :size="14" class="shrink-0 text-error-text" aria-label="Failed" />
        <TriangleAlert v-else-if="s.state === 'warn'" :size="14" class="shrink-0 text-idle-text" aria-label="Note" />
        <Circle v-else :size="12" class="mx-px shrink-0 text-muted/60" aria-hidden="true" />
        <span class="min-w-0" :class="s.state === 'todo' && 'text-muted'"><template v-for="(p, i) in parts(s.text)" :key="i"><code v-if="p.code" class="inline-block max-w-full truncate rounded-[4px] border border-border bg-panel-bg px-1 align-bottom font-mono text-[12px] leading-[18px] whitespace-nowrap" :title="p.text">{{ p.text }}</code><template v-else>{{ p.text }}</template></template></span>
        <span v-if="s.secs != null && (s.state === 'done' || s.state === 'warn')" class="ml-auto shrink-0 text-xs text-muted tabular-nums">{{ secs(s.secs) }}</span>
      </div>
    </div>
    <p v-if="footer" class="mx-0.5 mt-1.5 mb-0 text-[12.5px]" :class="footerTone" data-testid="sandbox-footer"><template v-for="(p, i) in parts(footer)" :key="i"><code v-if="p.code" class="rounded-[4px] border border-border bg-panel-bg px-1 font-mono text-[12px]">{{ p.text }}</code><template v-else>{{ p.text }}</template></template><template v-if="asker"> {{ asker.displayName }}</template></p>
    <div v-if="meta.state === 'lost' && !meta.afreshBy" class="mt-2 flex flex-wrap items-center gap-2">
      <Button size="sm" data-testid="sandbox-afresh" :disabled="starting" @click="startAfresh"><RotateCw :size="14" aria-hidden="true" />Start afresh</Button>
      <span class="text-xs text-muted">Anything waiting for {{ handle }} goes to the new sandbox.</span>
      <span v-if="error" class="text-xs text-error-text" role="alert">{{ error }}</span>
    </div>
  </div>
</template>
