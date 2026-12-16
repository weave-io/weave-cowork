<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { Lock } from 'lucide-vue-next'
import { store } from '../../store'
import { toast } from '../../toast'
import { agentsYouSee, inYourProjects, loadAgentsInYourProjects } from '../../agentsYouSee'
import {
  forgetsWhat, knobLabel, KNOB_LAYERS, loadAgentKnobs, loadProjectKnobs, loadServerKnobs, saveAgentKnobs, saveProjectKnobs, saveServerKnobs,
  type AgentKnobs, type MemoryLayer, type ProjectKnobs, type ServerKnobs,
} from '../../memory'
import { Switch } from '@/components/ui/switch'
import { confirmAction } from '@/components/ui/confirm'
import SettingsPage from './SettingsPage.vue'

// Settings › Memory (memory, slice 4; step 13 of mockups/cowork/memory.html): the knobs, where each lives. The server's for admins (memory on,
// paused or off and forget; the layers in use; the budget; how long a learned memory lasts), a project's for its leads, an agent's for whoever
// answers for it. Anyone sees them; only whoever may change one can. A person's own switches are on Memory › Yours. Nothing here shows anyone's
// memories or how many.
const router = useRouter()
const server = ref<ServerKnobs | null>(null), project = ref<ProjectKnobs | null>(null), agent = ref<AgentKnobs | null>(null), busy = ref(false)
const projectId = ref<number | null>(store.projects[0]?.id ?? null)
const agents = computed(() => agentsYouSee(store.members, { meId: store.meId, isAdmin: store.isAdmin, inYourProjects: inYourProjects.value }))
const agentId = ref<number | null>(null)
onMounted(async () => { loadAgentsInYourProjects(); try { server.value = await loadServerKnobs() } catch { server.value = null } })
watch(projectId, async id => { project.value = id == null ? null : await loadProjectKnobs(id).catch(() => null) }, { immediate: true })
watch(agents, a => { if (agentId.value == null || !a.some(x => x.id === agentId.value)) agentId.value = a[0]?.id ?? null }, { immediate: true })
watch(agentId, async id => { agent.value = id == null ? null : await loadAgentKnobs(id).catch(() => null) }, { immediate: true })

async function act(run: () => Promise<unknown>, said = 'Saved.') {
  if (busy.value) return
  busy.value = true
  try { await run(); toast(said) } catch (e) { toast(e instanceof Error ? e.message : 'Try again.') } finally { busy.value = false }
}
async function setServer(change: Partial<ServerKnobs>) {
  const was = server.value
  if (!was) return
  const next = { ...was, ...change }
  const forgets = forgetsWhat(was, next, store.serverName)
  if (forgets && !(await confirmAction({ title: next.mode === 'off' ? 'Turn memory off and forget everything?' : 'Turn this off and forget it?', body: forgets, confirmLabel: 'Forget it', destructive: true }))) return
  await act(async () => { await saveServerKnobs({ mode: next.mode, layersOff: next.layersOff, budget: next.budget, lifetime: next.lifetime }); server.value = await loadServerKnobs() })
}
const toggleLayer = (l: MemoryLayer, on: boolean) => server.value && setServer({ layersOff: on ? server.value.layersOff.filter(x => x !== l) : [...server.value.layersOff, l] })
async function setProject(change: Partial<ProjectKnobs>) {
  const p = project.value
  if (!p) return
  await act(async () => { await saveProjectKnobs(p.projectId, { saves: change.saves ?? p.saves, edit: change.edit ?? p.edit }); project.value = await loadProjectKnobs(p.projectId) })
}
async function setAgent(change: Partial<AgentKnobs>) {
  const a = agent.value
  if (!a) return
  await act(async () => { await saveAgentKnobs(a.agentId, { startsOff: change.startsOff ?? a.startsOff, maySave: change.maySave ?? a.maySave }); agent.value = await loadAgentKnobs(a.agentId) })
}
const toggleStart = (l: MemoryLayer, on: boolean) => agent.value && setAgent({ startsOff: on ? agent.value.startsOff.filter(x => x !== l) : [...agent.value.startsOff, l] })

const MODES = [{ v: 'on', l: 'On' }, { v: 'paused', l: 'Paused' }, { v: 'off', l: 'Off and forget' }] as const
const BUDGETS = [{ v: 1000, l: '1,000 tokens' }, { v: 2000, l: '2,000' }, { v: 4000, l: '4,000' }] as const
const LIFETIMES = [{ v: 'doubling', l: '7 days of use' }, { v: '28', l: '28 days' }, { v: 'forever', l: 'Until forgotten' }] as const
const SAVES = [{ v: 'now', l: 'Straight away' }, { v: 'suggest', l: 'As suggestions' }, { v: 'off', l: 'Not saved' }] as const
const EDITS = [{ v: 'anyone', l: 'Anyone in the project' }, { v: 'leads', l: 'Leads only' }] as const
const MAY_SAVE = [{ v: true, l: 'Yes' }, { v: false, l: 'No' }] as const
const projectWho = computed(() => project.value?.canChange ? 'Its leads' : 'Its leads · you can see these, not change them')
const agentWho = computed(() => `${agent.value?.team ? 'Admins, as it is a team agent' : 'Its owner'}${agent.value?.canChange ? '' : ' · you can see these, not change them'}`)
</script>
<template>
  <SettingsPage title="Memory" description="What agents carry from one thread to the next, and who decides how. Each person's own switches are on Memory › Yours, where only they see them." wide>
    <div class="grid gap-3.5 lg:grid-cols-2" data-testid="memory-settings">
      <section v-if="server" class="box" data-testid="memory-knobs-server" :data-can-change="server.canChange">
        <h4><span class="dot" style="background: var(--accent)" />{{ store.serverName }}</h4>
        <div class="who">Admins{{ server.canChange ? '' : ' · you can see these, not change them' }}</div>
        <div class="knob">
          <div class="q">Memory</div><div class="h">Paused keeps every memory but stops using and saving them.</div>
          <div class="seg" role="group" aria-label="Memory" data-knob="mode">
            <button v-for="o in MODES" :key="o.v" type="button" :aria-pressed="server.mode === o.v" :disabled="!server.canChange || busy" :data-v="o.v" @click="setServer({ mode: o.v })">{{ o.l }}</button>
          </div>
        </div>
        <div class="knob">
          <div class="q">Layers in use</div><div class="h">Turning one off forgets what's in it, for everyone.</div>
          <div class="flex flex-wrap gap-x-4 gap-y-2">
            <label v-for="k in KNOB_LAYERS" :key="k.layer" class="flex items-center gap-2 text-[13px]" :data-layer="k.layer">
              <Switch :model-value="!server.layersOff.includes(k.layer)" :disabled="!server.canChange || busy || server.mode === 'off'" :aria-label="knobLabel(k.label, store.serverName)"
                @update:model-value="v => toggleLayer(k.layer, v === true)" />{{ knobLabel(k.label, store.serverName) }}
            </label>
          </div>
        </div>
        <div class="knob">
          <div class="q">Budget per harness session</div><div class="h">Over budget: told before learned, most used first; the rest listed by title for the agent to read.</div>
          <div class="seg" role="group" aria-label="Budget per harness session" data-knob="budget">
            <button v-for="o in BUDGETS" :key="o.v" type="button" :aria-pressed="server.budget === o.v" :disabled="!server.canChange || busy" :data-v="o.v" @click="setServer({ budget: o.v })">{{ o.l }}</button>
          </div>
        </div>
        <div class="knob">
          <div class="q">A learned memory lasts</div><div class="h">7 days of use doubles each time it's learned again, up to 56. Told memories last until someone forgets them.</div>
          <div class="seg" role="group" aria-label="A learned memory lasts" data-knob="lifetime">
            <button v-for="o in LIFETIMES" :key="o.v" type="button" :aria-pressed="server.lifetime === o.v" :disabled="!server.canChange || busy" :data-v="o.v" @click="setServer({ lifetime: o.v })">{{ o.l }}</button>
          </div>
        </div>
        <div class="knob fixed"><Lock :size="13" aria-hidden="true" /><span>People's own memories and direct messages: admins can't read, count or export them. Turning "People" off forgets them all.</span></div>
      </section>

      <section class="box" data-testid="memory-knobs-project" :data-can-change="project?.canChange">
        <h4><span class="dot" style="background: var(--running)" />
          <select v-if="store.projects.length > 1" v-model="projectId" class="pick" aria-label="Project" data-testid="memory-knobs-project-pick">
            <option v-for="p in store.projects" :key="p.id" :value="p.id">{{ p.name }}</option>
          </select>
          <template v-else>{{ project?.name ?? 'A project' }}</template>
        </h4>
        <template v-if="project">
          <div class="who">{{ projectWho }}</div>
          <div class="knob">
            <div class="q">Agents' memories</div><div class="h">Straight away shows each save in its thread with Undo. As suggestions, a lead keeps or drops each one on the project's memory page.</div>
            <div class="seg" role="group" aria-label="Agents' memories" data-knob="saves">
              <button v-for="o in SAVES" :key="o.v" type="button" :aria-pressed="project.saves === o.v" :disabled="!project.canChange || busy" :data-v="o.v" @click="setProject({ saves: o.v })">{{ o.l }}</button>
            </div>
          </div>
          <div class="knob">
            <div class="q">Who may edit or forget</div>
            <div class="seg" role="group" aria-label="Who may edit or forget" data-knob="edit">
              <button v-for="o in EDITS" :key="o.v" type="button" :aria-pressed="project.edit === o.v" :disabled="!project.canChange || busy" :data-v="o.v" @click="setProject({ edit: o.v })">{{ o.l }}</button>
            </div>
          </div>
        </template>
        <p v-else class="m-0 text-[13px] text-muted">You're in no project yet.</p>
      </section>

      <section class="box" data-testid="memory-knobs-agent" :data-can-change="agent?.canChange">
        <h4><span class="dot" style="background: var(--researcher, var(--idle))" />
          <select v-if="agents.length > 1" v-model="agentId" class="pick" aria-label="Agent" data-testid="memory-knobs-agent-pick">
            <option v-for="a in agents" :key="a.id" :value="a.id">{{ a.handle }}</option>
          </select>
          <template v-else>{{ agent?.handle ?? 'An agent' }}</template>
        </h4>
        <template v-if="agent">
          <div class="who">{{ agentWho }}</div>
          <div class="knob">
            <div class="q">Starts with</div>
            <div class="flex flex-wrap gap-x-4 gap-y-2">
              <label v-for="k in KNOB_LAYERS" :key="k.layer" class="flex items-center gap-2 text-[13px]" :data-layer="k.layer">
                <Switch :model-value="!agent.startsOff.includes(k.layer)" :disabled="!agent.canChange || busy" :aria-label="knobLabel(k.agentLabel, store.serverName)"
                  @update:model-value="v => toggleStart(k.layer, v === true)" />{{ knobLabel(k.agentLabel, store.serverName) }}
              </label>
            </div>
          </div>
          <div class="knob">
            <div class="q">May save what it learns</div><div class="h">Always to where it learned it: a project, a private channel, a person's direct message.</div>
            <div class="seg" role="group" aria-label="May save what it learns" data-knob="maySave">
              <button v-for="o in MAY_SAVE" :key="String(o.v)" type="button" :aria-pressed="agent.maySave === o.v" :disabled="!agent.canChange || busy" :data-v="String(o.v)" @click="setAgent({ maySave: o.v })">{{ o.l }}</button>
            </div>
          </div>
        </template>
        <p v-else class="m-0 text-[13px] text-muted">No agent you can see yet.</p>
      </section>

      <section class="box" data-testid="memory-knobs-thread">
        <h4><span class="dot" style="background: var(--idle)" />Off the record</h4>
        <div class="who">Whoever started a thread, or a lead</div>
        <div class="knob"><div class="q">In a thread's menu</div><div class="h">Nothing new is saved from it, and it says so at the top. Agents still start with what they know.</div></div>
        <div class="knob"><div class="q">Your own switches</div><div class="h">What agents learn about you, and which of your memories go into shared threads you start.</div>
          <button type="button" class="link" data-testid="memory-knobs-yours" @click="router.push('/memory?tab=yours')">Memory › Yours</button></div>
      </section>
    </div>
  </SettingsPage>
</template>
<style scoped>
.box { display: grid; align-content: start; gap: 12px; padding: 14px 16px; border: 1px solid var(--border); border-radius: var(--radius-card); background: var(--card-bg); }
.box h4 { margin: 0; display: flex; align-items: center; gap: 8px; font-size: 14px; font-weight: 600; }
.dot { width: 8px; height: 8px; border-radius: 999px; flex: none; }
.who { margin-top: -8px; font-size: 12px; color: var(--muted); }
.knob { display: grid; gap: 6px; }
.q { font-size: 13px; font-weight: 500; }
.h { font-size: 12.5px; color: var(--muted); max-width: 62ch; }
.seg { display: inline-flex; flex-wrap: wrap; gap: 2px; padding: 2px; width: fit-content; max-width: 100%; border: 1px solid var(--border); border-radius: var(--radius-btn); }
.seg button { border: 0; border-radius: 5px; padding: 4px 10px; font-size: 12.5px; background: transparent; color: var(--muted); cursor: pointer; }
.seg button[aria-pressed='true'] { background: color-mix(in srgb, var(--text) 10%, transparent); color: var(--text); font-weight: 500; }
.seg button:not([aria-pressed='true']):not(:disabled):hover { color: var(--text); }
.seg button:disabled { cursor: default; }
.seg button:disabled:not([aria-pressed='true']) { opacity: 0.6; }
.fixed { display: flex; grid-template-columns: none; gap: 6px; align-items: flex-start; font-size: 12.5px; color: var(--muted); }
.pick { min-width: 0; max-width: 100%; border: 1px solid var(--border); border-radius: var(--radius-btn); background: transparent; color: var(--text); font: inherit; font-size: 14px; font-weight: 600; padding: 1px 6px; }
.link { justify-self: start; border: 0; padding: 0; background: transparent; color: var(--accent-text); font-size: 12.5px; cursor: pointer; }
.link:hover { text-decoration: underline; }
</style>
