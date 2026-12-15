<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { get, post, ApiError } from '../../api'
import { store, loadBootstrap, memberById } from '../../store'
import type { Member } from '../../types'
import StatusDot from '../StatusDot.vue'
import { Button } from '@/components/ui/button'
import { ErrorNote } from '@/components/ui/error-note'
import { confirmAction } from '@/components/ui/confirm'
import { Term } from '@/components/ui/term'

// An agent's page › Where it runs: a team agent's harness and sandbox image, and for admins the pools and how many of its sandboxes run now; a
// personal agent's machine, harness command and agent folder, and Disconnect for its owner or an admin (its runner's token stops working).
interface Pool { id: number; name: string; online: boolean; enrolled: boolean; sandboxes: { agent: string; state: string }[] }
const props = defineProps<{ agent: Member }>()
const router = useRouter()
const team = computed(() => props.agent.placement === 'pool')
const owner = computed(() => memberById(props.agent.ownerId ?? 0)?.displayName ?? 'its owner')
const mayAdmin = computed(() => store.isAdmin || props.agent.ownerId === store.meId)
const command = computed(() => (props.agent.harnessCommand ?? []).map(a => /\s/.test(a) ? `"${a}"` : a).join(' '))
// the pools that have connected, as its boundary counts them
const pools = ref<Pool[] | null>(null), error = ref('')
async function load() { if (team.value && store.isAdmin) { try { pools.value = ((await get('/where')).pools as Pool[]).filter(p => p.enrolled) } catch { /* the row stays out */ } } }
onMounted(load)
watch(() => store.viewsVersion, load)
const running = computed(() => (pools.value ?? []).flatMap(p => p.sandboxes).filter(s => s.agent === props.agent.handle && ['starting', 'resuming', 'running', 'suspending'].includes(s.state)).length)
async function disconnect() {
  if (!(await confirmAction({ destructive: true, title: `Disconnect ${props.agent.displayName}?`, body: 'Its runner’s token stops working.', confirmLabel: 'Disconnect' }))) return
  error.value = ''
  try { await post(`/agents/${props.agent.id}/disconnect`); await loadBootstrap() } catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' }
}
</script>
<template>
  <div data-testid="agent-where">
    <template v-if="team">
      <p class="pd">Each thread gets its own <Term term="sandbox">sandbox</Term> on whichever <Term term="pool">pool</Term> has a free slot. It never runs on anyone's machine.</p>
      <div class="kv">
        <span class="k">Harness command</span><code>{{ command }}</code>
        <span class="k">Sandbox image</span><code>{{ agent.image ?? 'the harness’s own' }}</code>
        <span class="k">Model</span><span><code>{{ agent.model }}</code> <span class="text-xs text-muted">through CoWork's gateway</span></span>
        <template v-if="pools">
          <span class="k">Pools</span>
          <span class="flex flex-wrap items-center gap-1.5" data-testid="agent-pools">
            <span v-for="p in pools" :key="p.id" class="chip" :class="p.online ? 'ok' : 'warn'"><StatusDot :state="p.online ? 'online' : 'offline'" />{{ p.name }}</span>
            <span v-if="!pools.length" class="text-muted">None connected yet.</span>
            <button type="button" class="lnk" data-testid="agent-where-agents-run" @click="router.push('/settings/where-agents-run')">Where agents run</button>
          </span>
          <span class="k">Sandboxes now</span><span data-testid="agent-sandboxes">{{ running }} running</span>
        </template>
      </div>
    </template>
    <template v-else>
      <p class="pd">{{ owner }}'s <Term term="machine">machine</Term> runs it, through cowork-runner. The runner connects out to CoWork, so the machine doesn't need to be reachable.</p>
      <div class="kv">
        <span class="k">Machine</span>
        <span class="flex items-center gap-1.5" data-testid="agent-machine"><StatusDot :state="agent.online ? 'online' : 'offline'" />{{ agent.runnerHost ?? 'not connected yet' }}<template v-if="agent.runnerHost"> · {{ agent.online ? 'online' : 'offline' }}</template></span>
        <span class="k">Harness command</span><code>{{ command }}</code>
        <template v-if="agent.agentFolder"><span class="k">Agent folder</span><code>{{ agent.agentFolder }}</code></template>
      </div>
      <div v-if="mayAdmin && agent.connected" class="mt-3 flex gap-2"><Button size="sm" variant="outline" data-testid="disconnect-agent" @click="disconnect">Disconnect</Button></div>
    </template>
    <ErrorNote v-if="error" :message="error" class="mt-3" />
  </div>
</template>
<style scoped>
.pd { margin: 0 0 16px; max-width: 680px; font-size: 13.5px; color: var(--muted); }
.kv { display: grid; grid-template-columns: 150px 1fr; gap: 10px 14px; align-items: baseline; font-size: 13px; border: 1px solid var(--border); border-radius: var(--radius-card); background: var(--card-bg); padding: 14px 16px; }
.kv .k { color: var(--muted); }
.kv code { font-family: var(--font-mono-stack); font-size: 12px; background: none; padding: 0; }
.chip { display: inline-flex; align-items: center; gap: 5px; font-size: 11.5px; font-weight: 500; padding: 1px 8px; border-radius: 999px; background: color-mix(in srgb, var(--text) 7%, transparent); color: var(--muted); white-space: nowrap; }
.chip.ok { background: color-mix(in srgb, var(--running) 14%, transparent); color: var(--running-text); }
.chip.warn { background: color-mix(in srgb, var(--idle) 16%, transparent); color: var(--idle-text); }
.lnk { border: 0; background: none; padding: 0; color: var(--accent-text); font-size: 13px; cursor: pointer; }
.lnk:hover { text-decoration: underline; }
@media (max-width: 639px) { .kv { grid-template-columns: 1fr; gap: 2px; } .kv .k { margin-top: 8px; } .kv .k:first-child { margin-top: 0; } }
</style>
