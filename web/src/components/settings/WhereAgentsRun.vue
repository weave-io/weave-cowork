<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { Copy, Check, Plus, Server, Boxes, Hash, Clock, Trash2, TriangleAlert } from 'lucide-vue-next'
import { get, post, del, ApiError } from '../../api'
import { confirmAction } from '@/components/ui/confirm'
import { formatTime } from '@/lib/format'
import { store } from '../../store'
import SettingsPage from './SettingsPage.vue'
import SandboxTimes from './SandboxTimes.vue'
import StatusDot from '../StatusDot.vue'
import RunnerVersionLine from '../RunnerVersionLine.vue'
import { sandboxImageAdvice, type RunnerVersion } from '../../version'
import { Button } from '@/components/ui/button'
import { EmptyState } from '@/components/ui/empty-state'
import { ErrorNote } from '@/components/ui/error-note'
import { Spinner } from '@/components/ui/spinner'
import { Term } from '@/components/ui/term'

// Settings › Where agents run: the machines people connected for their personal agents (a row per agent's runner) and the pools that start a sandbox per thread for team agents.
// Admins add a pool here: a one-time code and the command to run on the pool's machine. How long a pool's idle sandbox runs, and how long a done
// thread's volume is kept, are here too (they were in Server settings).
interface Where {
  // version: what its runner said it was when it last connected, beside the server's (null: it never connected)
  runners: { agentId: number; handle: string; host: string | null; online: boolean; connected: boolean; owner: string | null; ownerId: number | null; version: RunnerVersion | null }[]
  pools: { id: number; name: string; host: string | null; slots: number; memoryMb: number | null; online: boolean; enrolled: boolean; busy: number; waiting: number
    lastSeen: number | null; offlineSince: number | null; version: RunnerVersion | null
    // a sandbox's version: what its runner (its image's build) said since it last started; null until it connects, and once it stops
    sandboxes: { id: number; threadId: number; state: string; agent: string; channel: string | null; title: string | null; startedBy: string | null; waiting: number
      image: string | null; version: RunnerVersion | null }[] }[]
}
const w = ref<Where | null>(null), error = ref('')
const adding = ref<{ poolId: number; name: string; command: string } | null>(null), copied = ref(false), busy = ref(false)
async function load() { try { w.value = await get('/where') } catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' } }
onMounted(load)
watch(() => store.members, load)                 // a pool or a runner came or went (the server says bootstrap-changed)
watch(() => store.viewsVersion, load)
const added = computed(() => adding.value ? w.value?.pools.find(p => p.id === adding.value!.poolId && p.online) ?? null : null)
async function addPool() {
  error.value = ''; busy.value = true
  try { adding.value = await post('/pools', {}); await load() } catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' } finally { busy.value = false }
}
async function copy() { try { await navigator.clipboard.writeText(adding.value!.command); copied.value = true } catch { /* http */ } }
// brief 1.1: an offline pool says for how long and what waits for it (their workspaces are there); an admin can remove it for good
type PoolInfo = Where['pools'][number]
type SandboxInfo = PoolInfo['sandboxes'][number]
const now = ref(Date.now())
const tick = setInterval(() => { now.value = Date.now() }, 30_000)
onBeforeUnmount(() => clearInterval(tick))
function offlineFor(p: PoolInfo) {
  const min = Math.max(1, Math.round((now.value - (p.offlineSince ?? now.value)) / 60_000))
  return min < 60 ? `offline for ${min} minute${min === 1 ? '' : 's'}` : `offline for ${Math.round(min / 60)} hour${Math.round(min / 60) === 1 ? '' : 's'}`
}
const thread = (s: SandboxInfo) => `“${s.title ?? 'a thread'}”`
function sandboxState(s: SandboxInfo) {
  if (s.waiting > 0 && ['waiting', 'offline'].includes(s.state)) return `${s.waiting} message${s.waiting === 1 ? '' : 's'} waiting`
  return ({ suspended: 'stopped, workspace kept', kept: 'stopped, workspace kept', offline: 'stopped, workspace kept', waiting: 'waiting' } as Record<string, string>)[s.state] ?? s.state
}
const others = (p: PoolInfo) => w.value?.pools.some(o => o.id !== p.id && o.enrolled && o.online)
async function remove(p: PoolInfo) {
  const list = p.sandboxes.map(s => `${thread(s)} in #${s.channel}${s.startedBy ? ` (${s.startedBy}’s)` : ''}`).join('; ')
  const n = p.sandboxes.length
  await confirmAction({
    title: `Remove ${p.name}?`, destructive: true, confirmLabel: `Remove ${p.name}`, busyLabel: 'Removing…', errorMessage: `Couldn't remove ${p.name}.`,
    body: n === 0 ? 'It can’t connect again. No thread has its workspace there.'
      : `It can’t connect again, and the sandboxes on it can’t come back. ${n === 1 ? 'One thread has its' : `${n} threads have their`} workspace on ${p.name}; ${n === 1 ? 'its branch and harness session go' : 'their branches and harness sessions go'} with it, including anything not pushed: ${list}. Each thread says so, and anyone in it can start afresh on another pool.`,
    run: async () => { await del(`/pools/${p.id}`); await load() },
  })
}
// a pool's sandboxes whose runners are older than the server (or don't say) come from an older image on its machine: said once per image, the image in
// the mono face as cowork-runner is for a machine
function imageAdvice(p: PoolInfo) {
  const images = [...new Set(p.sandboxes.filter(s => s.version).map(s => s.image))]
  return images.flatMap(image => {
    const text = sandboxImageAdvice(p.sandboxes.filter(s => s.image === image && s.version).map(s => s.version!), { image, host: p.host })
    if (!text) return []
    const i = image ? text.indexOf(image) : -1
    return [{ image: image ?? '', before: i < 0 ? text : text.slice(0, i), after: i < 0 ? '' : text.slice(i + image!.length) }]
  })
}
const memory = (mb: number | null) => mb == null ? '' : mb >= 1024 && mb % 1024 === 0 ? `${mb / 1024} GB` : `${mb} MB`
</script>
<template>
  <SettingsPage title="Where agents run">
    <template #description><Term term="team">Team agents</Term> run in <Term term="sandbox">sandboxes</Term> on the server's <Term term="pool">pools</Term>, one sandbox per thread. <Term term="personal">Personal agents</Term> run on their owners' <Term term="machine">machines</Term>. Both connect out to CoWork; nothing needs to reach them.</template>
    <Spinner v-if="!w && !error" />
    <template v-if="w">
      <div class="mb-1 flex items-center gap-2">
        <h3 class="m-0 text-[11px] font-semibold tracking-[0.05em] text-muted uppercase">Pools — {{ w.pools.filter(p => p.enrolled).length }}</h3>
        <span v-if="w.pools.some(p => p.enrolled && p.offlineSince)" class="text-[12.5px] text-muted" data-testid="pools-offline">· {{ w.pools.some(p => p.enrolled && p.online) ? `${w.pools.filter(p => p.enrolled && p.offlineSince).length} offline` : 'none online' }}</span>
        <Button v-if="!adding" size="sm" variant="outline" class="ml-auto" data-testid="add-pool" :disabled="busy" @click="addPool"><Plus :size="14" />Add a pool</Button>
      </div>
      <div v-if="adding && !added" class="mb-3 rounded-card border border-border bg-card-bg p-3" data-testid="pool-code">
        <p class="mt-0 text-[13px]">On a Linux machine with rootless podman and the sandbox image, run this. The code works once and expires in 10 minutes. <b>--slots</b> is how many sandboxes it runs at once, <b>--memory</b> each one's limit.</p>
        <div class="flex items-center gap-2 rounded-btn border border-border bg-panel-bg p-2"><code class="flex-1 bg-transparent font-mono text-[12.5px] break-all" data-testid="pool-command">{{ adding.command }}</code><Button size="sm" variant="outline" @click="copy"><Check v-if="copied" :size="14" /><Copy v-else :size="14" />{{ copied ? 'Copied' : 'Copy' }}</Button></div>
        <p class="mb-0 mt-2 flex items-center gap-2 text-[13px] text-muted"><StatusDot state="waiting" />Waiting for {{ adding.name }} to connect…</p>
      </div>
      <p v-if="added" class="mt-0 mb-3 flex items-center gap-2 text-[13px] font-semibold" data-testid="pool-connected"><StatusDot state="online" />{{ added.name }} is connected with {{ added.slots }} slots</p>
      <EmptyState v-if="!w.pools.some(p => p.enrolled)" compact bordered title="No pools yet" description="A pool starts a sandbox for each thread of a team agent. Add one to use team agents." />
      <ul class="m-0 mb-5 list-none p-0" data-testid="pools">
        <li v-for="p in w.pools.filter(x => x.enrolled)" :key="p.id" class="border-b border-border py-2.5" :data-pool="p.name">
          <div class="flex flex-wrap items-center gap-2.5">
            <Boxes :size="16" class="text-muted" aria-hidden="true" />
            <b class="font-semibold">{{ p.name }}</b>
            <span class="text-xs text-muted">{{ p.host }}</span>
            <span class="flex items-center gap-1.5 text-xs" :class="p.online ? 'text-running-text' : p.offlineSince ? 'text-idle-text' : 'text-muted'" data-testid="pool-state"><StatusDot :state="p.online ? 'online' : 'offline'" />{{ p.online ? 'online' : p.offlineSince ? offlineFor(p) : 'offline' }}</span>
            <span class="ml-auto text-[12.5px] text-muted" data-testid="pool-slots"><template v-if="p.offlineSince && p.lastSeen">last seen {{ formatTime(p.lastSeen) }} · </template>{{ p.offlineSince ? `${p.slots} slots` : `${p.busy} of ${p.slots} slots busy` }} · {{ memory(p.memoryMb) }} each<template v-if="p.waiting && !p.offlineSince"> · {{ p.waiting }} waiting</template></span>
          </div>
          <RunnerVersionLine v-if="p.version" :version="p.version" :host="p.host" class="mt-1 pl-[26px]" />
          <ul v-if="p.sandboxes.length" class="m-0 mt-1.5 grid list-none gap-0.5 pl-[26px]">
            <li v-for="s in p.sandboxes" :key="s.id" class="text-[12.5px] text-muted" :data-sandbox="s.id">
              <div class="flex flex-wrap items-center gap-x-2">
                <StatusDot :state="s.state === 'running' ? 'online' : s.waiting > 0 ? 'waiting' : 'offline'" /><b class="font-medium text-text">@{{ s.agent }}</b>
                <span>in <template v-if="s.title">{{ thread(s) }} in </template><Hash :size="11" class="-mr-0.5 inline" aria-hidden="true" />{{ s.channel }}<template v-if="s.startedBy"> · {{ s.startedBy }}’s</template></span>
                <span :class="s.waiting > 0 && 'text-idle-text'">· {{ sandboxState(s) }}</span>
              </div>
              <!-- its runner's version (its image's build) under it, as the pool's is under the pool -->
              <RunnerVersionLine v-if="s.version" :version="s.version" :host="p.host" no-advice class="pl-4" data-testid="sandbox-runner-version" />
            </li>
          </ul>
          <p v-for="a in imageAdvice(p)" :key="a.image" class="mt-1.5 mb-0 ml-[26px] flex items-start gap-2 rounded-btn bg-idle/10 px-2.5 py-2 text-[12.5px] text-muted" data-testid="sandbox-image-advice">
            <TriangleAlert :size="13" class="mt-[3px] shrink-0 text-idle-text" aria-hidden="true" />
            <span>{{ a.before }}<code v-if="a.after || a.image" class="font-mono text-[11.5px]">{{ a.image }}</code>{{ a.after }}</span>
          </p>
          <template v-if="p.offlineSince">
            <p v-if="p.sandboxes.length" class="mt-2 mb-0 ml-[26px] flex items-start gap-2 rounded-btn bg-idle/10 px-2.5 py-2 text-[12.5px] text-muted" data-testid="pool-why">
              <Clock :size="13" class="mt-[3px] shrink-0 text-idle-text" aria-hidden="true" />
              <span>These threads’ workspaces are on {{ p.name }}, so they wait for it and pick up where they were when it’s back. {{ others(p) ? `New threads go to other pools.` : 'New threads wait for any pool.' }}</span>
            </p>
            <div class="mt-2 ml-[26px]"><Button size="sm" variant="outline" :data-testid="`remove-pool-${p.name}`" @click="remove(p)"><Trash2 :size="14" aria-hidden="true" />Remove {{ p.name }}…</Button></div>
          </template>
        </li>
      </ul>

      <SandboxTimes class="mb-5" />

      <h3 class="m-0 mb-1 text-[11px] font-semibold tracking-[0.05em] text-muted uppercase">Machines — {{ w.runners.length }}</h3>
      <EmptyState v-if="!w.runners.length" compact bordered title="No machines" description="Someone connects their machine for a personal agent of their own (New agent)." />
      <ul class="m-0 list-none p-0" data-testid="runners">
        <li v-for="r in w.runners" :key="r.agentId" class="border-b border-border py-2" :data-runner="r.handle">
          <div class="flex items-center gap-2.5">
            <Server :size="15" class="text-muted" aria-hidden="true" />
            <span class="font-medium">{{ r.host ?? 'not connected yet' }}</span>
            <span class="text-xs text-muted">serves @{{ r.handle }} · {{ r.owner }}'s</span>
            <span class="ml-auto flex items-center gap-1.5 text-xs text-muted"><StatusDot :state="r.online ? 'online' : 'offline'" />{{ r.online ? 'online' : r.connected ? 'offline' : 'never connected' }}</span>
          </div>
          <RunnerVersionLine v-if="r.version" :version="r.version" :host="r.host" :owner="r.owner" :is-you="r.ownerId === store.meId" class="mt-1 pl-[25px]" />
        </li>
      </ul>
    </template>
    <ErrorNote v-if="error" :message="error" class="mt-3" />
  </SettingsPage>
</template>
