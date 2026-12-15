<script setup lang="ts">
import { computed, ref } from 'vue'
import { useRouter } from 'vue-router'
import { Laptop, Plus, ChevronRight } from 'lucide-vue-next'
import { post, ApiError } from '../../api'
import { store, loadBootstrap } from '../../store'
import { agentSettingsPath, newAgentPath } from '../../settings'
import { draft } from '../../newAgent'
import type { Member } from '../../types'
import SettingsPage from './SettingsPage.vue'
import StatusDot from '../StatusDot.vue'
import { Button } from '@/components/ui/button'
import { EmptyState } from '@/components/ui/empty-state'
import { ErrorNote } from '@/components/ui/error-note'
import { confirmAction } from '@/components/ui/confirm'
import { Term } from '@/components/ui/term'

// Settings › Your machines (docs/build/settings.md, slice 4; the prototype's Where agents run for Sam): what Where agents run is for someone who
// isn't an admin. The machines their own personal agents' runners are connected from, each with the agents it runs, and the agents whose runner
// hasn't connected yet. Disconnect stops the runner tokens of every agent on that machine, as each agent's page does for one.
const router = useRouter()
const mine = computed(() => store.members.filter(m => m.kind === 'agent' && !m.removed && m.placement !== 'pool' && m.ownerId === store.meId))
const machines = computed(() => {
  const on = mine.value.filter(a => a.connected && a.runnerHost)
  return [...new Set(on.map(a => a.runnerHost!))].sort().map(host => {
    const agents = on.filter(a => a.runnerHost === host)
    return { host, agents, online: agents.some(a => a.online) }
  })
})
const notYet = computed(() => mine.value.filter(a => !a.connected || !a.runnerHost))
const error = ref('')

async function disconnect(host: string, agents: Member[]) {
  const names = agents.map(a => `@${a.handle}`).join(', ')
  if (!(await confirmAction({ destructive: true, title: `Disconnect ${host}?`, body: `The runner token${agents.length === 1 ? '' : 's'} for ${names} stop${agents.length === 1 ? 's' : ''} working. To connect it again, run a new code there.`, confirmLabel: 'Disconnect' }))) return
  error.value = ''
  try { for (const a of agents) await post(`/agents/${a.id}/disconnect`); await loadBootstrap() } catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' }
}
// a machine connects for a personal agent: New agent, as a personal one, picks it or connects another
function connect() {
  if (!draft.kind) draft.kind = 'personal'
  router.push(newAgentPath)
}
</script>
<template>
  <SettingsPage title="Your machines">
    <template #description>Where your <Term term="personal">personal agents</Term> run. Each machine runs cowork-runner, which connects out to CoWork.</template>
    <EmptyState v-if="!machines.length && !notYet.length" compact bordered title="No machines yet" description="A machine connects when you make a personal agent: you run one command on it." />
    <ul v-if="machines.length || notYet.length" class="rows" data-testid="your-machines">
      <li v-for="m in machines" :key="m.host" class="row" :data-machine="m.host">
        <Laptop :size="16" class="shrink-0 text-muted" aria-hidden="true" />
        <div class="min-w-0 flex-1">
          <div class="flex flex-wrap items-center gap-2"><b class="font-medium">{{ m.host }}</b>
            <span class="chip" :class="m.online && 'ok'"><StatusDot :state="m.online ? 'online' : 'offline'" />{{ m.online ? 'online' : 'offline' }}</span></div>
          <div class="text-[12.5px] text-muted">Runs <template v-for="(a, i) in m.agents" :key="a.id"><template v-if="i">, </template><button type="button" class="lnk" @click="router.push(agentSettingsPath(a.handle))">@{{ a.handle }}</button></template></div>
        </div>
        <Button size="sm" variant="outline" data-testid="disconnect-machine" @click="disconnect(m.host, m.agents)">Disconnect</Button>
      </li>
      <li v-for="a in notYet" :key="a.id" class="row" :data-agent="a.handle">
        <Laptop :size="16" class="shrink-0 text-muted" aria-hidden="true" />
        <div class="min-w-0 flex-1">
          <div class="font-medium text-muted">Not connected yet</div>
          <div class="text-[12.5px] text-muted">For <button type="button" class="lnk" @click="router.push(agentSettingsPath(a.handle))">@{{ a.handle }}</button></div>
        </div>
        <ChevronRight :size="15" class="shrink-0 text-muted" aria-hidden="true" />
      </li>
    </ul>
    <p class="m-0 mt-3"><Button size="sm" variant="outline" data-testid="connect-machine" @click="connect"><Plus :size="14" />Connect a machine</Button></p>
    <ErrorNote v-if="error" :message="error" class="mt-3" />
  </SettingsPage>
</template>
<style scoped>
.rows { margin: 0; padding: 0; list-style: none; border: 1px solid var(--border); border-radius: var(--radius-card); background: var(--card-bg); overflow: hidden; }
.row { display: flex; align-items: center; gap: 12px; padding: 12px 16px; border-top: 1px solid var(--border); font-size: 13.5px; }
.row:first-child { border-top: 0; }
.chip { display: inline-flex; align-items: center; gap: 5px; font-size: 11.5px; font-weight: 500; padding: 1px 8px; border-radius: 999px; background: color-mix(in srgb, var(--text) 7%, transparent); color: var(--muted); }
.chip.ok { background: color-mix(in srgb, var(--running) 14%, transparent); color: var(--running-text); }
.lnk { border: 0; background: none; padding: 0; color: inherit; font: inherit; cursor: pointer; }
.lnk:hover { color: var(--text); text-decoration: underline; }
</style>
