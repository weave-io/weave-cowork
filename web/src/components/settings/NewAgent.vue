<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, reactive, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { Boxes, Laptop, ChevronLeft, ChevronRight, Check, TriangleAlert } from 'lucide-vue-next'
import { get, post, put, ApiError } from '../../api'
import { store, me, memberById, loadBootstrap } from '../../store'
import { draft, discardDraft, stepsFor, handleOf, missing, summary, typedSomething, projectReach, type Facts, type ProjectAnswer, type ProjectReach, type ToolsAnswer } from '../../newAgent'
import { whyNot, type HarnessProfile, type ModelProvider, type ProviderKind } from '../../modelProviders'
import SettingsPage from './SettingsPage.vue'
import Field from '../FormField.vue'
import NewAgentWhere from './new-agent/NewAgentWhere.vue'
import NewAgentModels from './new-agent/NewAgentModels.vue'
import NewAgentAccess from './new-agent/NewAgentAccess.vue'
import NewAgentSummary from './new-agent/NewAgentSummary.vue'
import NewAgentReady, { type Made } from './new-agent/NewAgentReady.vue'
import type { PoolState } from './new-agent/InlinePool.vue'
import { Button } from '@/components/ui/button'
import { ErrorNote } from '@/components/ui/error-note'
import { Spinner } from '@/components/ui/spinner'

// Settings › Agents › New agent (docs/build/settings.md, slice 3; the prototype mockups/cowork/settings.html, steps 4–8 and 11), at
// /settings/agents/new: kind, who it is, where it runs, models (team agents), what it may do, review, with "How @reviewer will work" beside them.
// It sets up what's missing on the way, without leaving: a pool, a model provider, a project. The draft is kept in newAgent.ts while you go elsewhere
// in Settings; Cancel throws it away, and once something is typed Escape doesn't. Creating sends the commands that exist: add the agent, enable it in
// each project, join channels.
const router = useRouter()
const crumb = { label: 'Agents', path: '/settings/agents' }
const steps = computed(() => stepsFor(draft.kind))
const current = computed(() => steps.value[Math.min(draft.step, steps.value.length - 1)]!)
const team = computed(() => draft.kind === 'team')
const you = computed(() => me.value?.displayName?.split(' ')[0] ?? 'you')
const admins = computed(() => store.members.filter(m => m.kind === 'person' && m.role === 'admin' && !m.removed).map(m => m.displayName.split(' ')[0]))

// what the server knows: harnesses, model providers and pools (admins: a team agent spends the server's), and what each project you see gives its agents
const profiles = ref<HarnessProfile[]>([]), providers = ref<ModelProvider[]>([]), kinds = ref<ProviderKind[]>([]), pools = ref<PoolState[]>([])
const reaches = reactive<Record<number, ProjectReach | undefined>>({})
const loadError = ref('')
const failed = (e: unknown) => { loadError.value = e instanceof ApiError ? e.message : 'Try again.' }
async function loadProviders() {
  const list = await get<{ providers: ModelProvider[]; kinds: ProviderKind[] }>('/settings/models/providers')
  providers.value = list.providers; kinds.value = list.kinds
}
async function loadPools() { pools.value = (await get<{ pools: PoolState[] }>('/where')).pools }
async function loadAdminFacts() {
  if (!store.isAdmin) return
  try { profiles.value = await get<HarnessProfile[]>('/agents/harness-profiles'); await Promise.all([loadProviders(), loadPools()]); fitProvider() } catch (e) { failed(e) }
}
async function loadReach(id: number) {
  try {
    const [p, tools] = await Promise.all([get<ProjectAnswer>(`/projects/${id}`), get<ToolsAnswer>(`/projects/${id}/tools`).catch(() => null)])
    reaches[id] = projectReach(p, tools, m => memberById(m)?.displayName ?? 'someone')
  } catch { /* the card says what it can without it */ }
}
const loadReaches = () => Promise.all(store.projects.map(p => loadReach(p.id)))
onMounted(() => { loadAdminFacts(); loadReaches() })
// a pool connected, a project was made or changed (the server says bootstrap-changed)
watch(() => [store.members, store.viewsVersion], () => { if (store.isAdmin) loadPools().catch(failed) })
watch(() => store.projects.map(p => p.id).join(), () => loadReaches())

const profile = computed(() => profiles.value.find(p => p.id === draft.profileId) ?? null)
const provider = computed(() => providers.value.find(p => p.id === draft.providerId) ?? null)
/** the provider stays when it fits the harness; otherwise the first that does, and its first model */
function fitProvider() {
  if (!profile.value) return
  if (!provider.value || whyNot(profile.value, provider.value)) draft.providerId = providers.value.find(p => !whyNot(profile.value!, p))?.id ?? null
  if (provider.value && provider.value.models.length && !provider.value.models.includes(draft.model)) draft.model = provider.value.models[0]!
}
watch(() => draft.profileId, fitProvider)
async function providerAdded(name: string) {
  try { await loadProviders(); draft.providerId = providers.value.find(p => p.name === name)?.id ?? draft.providerId; draft.model = ''; fitProvider() } catch (e) { failed(e) }
}

// a personal agent's machines: where your agents' runners are connected now
const machines = computed(() => {
  const mine = store.members.filter(m => m.kind === 'agent' && !m.removed && m.ownerId === store.meId && m.placement !== 'pool' && m.online && m.runnerHost)
  return [...new Set(mine.map(m => m.runnerHost!))].map(host => ({ host, agents: mine.filter(m => m.runnerHost === host).map(m => m.handle) }))
})
let machineDefaulted = false
watch(machines, ms => { if (!machineDefaulted && ms.length && draft.kind === 'personal' && draft.machine === null && !typedSomething(draft)) { draft.machine = ms[0]!.host; machineDefaulted = true } }, { immediate: true })

const facts = computed<Facts>(() => ({
  you: you.value,
  takenHandles: store.members.map(m => m.handle),
  onlinePools: pools.value.filter(p => p.enrolled && p.online).map(p => p.name),
  providers: providers.value.length,
  profile: profile.value, provider: provider.value,
  projects: draft.projects.map(id => reaches[id]).filter((p): p is ProjectReach => !!p),
}))
const gaps = computed(() => missing(draft, facts.value))
const lines = computed(() => summary(draft, facts.value))
const handle = computed(() => handleOf(draft.handle))
const name = computed(() => handle.value ? `@${handle.value}` : 'your agent')
const canGoOn = computed(() => current.value === 'Kind' ? !!draft.kind : current.value === 'Who it is' ? !gaps.value['Who it is'] : true)
function go(i: number) { if (i >= 0 && i < steps.value.length && (draft.kind || i === 0)) draft.step = i }
function pickKind(k: 'team' | 'personal') {
  if (k === 'team' && !store.isAdmin) return
  draft.kind = k
  if (k === 'personal' && draft.machine === null && machines.value.length) draft.machine = machines.value[0]!.host
}
const stepState = (i: number) => i === draft.step ? 'cur' : gaps.value[steps.value[i]!] && i < draft.step ? 'warn' : i < draft.step ? 'done' : ''

function cancel() { discardDraft(); router.push('/settings/agents') }
// Escape leaves Settings (Shell.vue) unless something prevented it: once a draft has something typed in it, it stays
function keepDraft(e: KeyboardEvent) {
  if (e.key !== 'Escape' || made.value || !typedSomething(draft)) return
  if (document.querySelector('[role=dialog], [role=alertdialog], [role=menu], [role=listbox]')) return
  e.preventDefault()
}
onMounted(() => window.addEventListener('keydown', keepDraft, { capture: true }))
onBeforeUnmount(() => window.removeEventListener('keydown', keepDraft, { capture: true }))

// Create: add the agent, then enable it in each project and join the channels picked; what didn't go through is said on the ready screen
const made = ref<Made | null>(null), busy = ref(false), error = ref('')
const message = (e: unknown) => e instanceof ApiError ? e.message : 'Try again.'
async function create() {
  error.value = ''; busy.value = true
  const d = { ...draft, projects: [...draft.projects], channels: [...draft.channels] }
  try {
    const body = d.kind === 'team'
      ? { handle: handle.value, about: d.about, instructions: d.instructions, placement: 'pool', harnessProfile: d.profileId, modelProviderId: d.providerId, model: d.model.trim(),
          ...(d.builtIn ? { builtIn: d.builtIn, displayName: d.displayName } : {}),
          ...(profile.value?.ownImage ? { harnessCommand: d.ownHarness, image: d.image } : {}) }
      : { handle: handle.value, about: d.about, instructions: d.instructions, harnessCommand: d.harnessCommand, agentFolder: d.agentFolder }
    const r = await post<{ agentId: number; handle: string; command?: string; teamAgent?: boolean }>('/agents', body)
    const problems: string[] = []
    for (const id of d.projects) {
      try { await put(`/projects/${id}/agents/${r.agentId}`, { takesWorkFrom: d.kind === 'team' ? 'members' : d.takesWorkFrom }) }
      catch (e) { problems.push(`Couldn't enable it in ${store.projects.find(p => p.id === id)?.name ?? 'a project'}: ${message(e)}`) }
    }
    for (const id of d.kind === 'personal' ? d.channels : []) {
      try { await put(`/channels/${id}/members/${r.agentId}`) } catch (e) { problems.push(`Couldn't add it to #${store.channels.find(c => c.id === id)?.name ?? 'a channel'}: ${message(e)}`) }
    }
    if (d.recordToolOutput) {
      try { const a = await get(`/agents/${r.agentId}`); await put(`/agents/${r.agentId}`, { ...a, recordToolOutput: true }) }
      catch (e) { problems.push(`Couldn't turn on recording full tool output: ${message(e)}`) }
    }
    await loadBootstrap()
    const projectChannel = d.projects.map(id => store.channels.find(c => c.projectId === id && c.kind === 'text')).find(Boolean)
    made.value = { agentId: r.agentId, handle: r.handle, teamAgent: !!r.teamAgent, command: r.command, machine: d.kind === 'personal' ? d.machine : null,
      channelId: projectChannel?.id ?? d.channels[0] ?? null, problems }
    discardDraft()
  } catch (e) { error.value = message(e) } finally { busy.value = false }
}
</script>
<template>
  <SettingsPage title="New agent" :crumb="crumb" wide>
    <template v-if="!made" #actions><Button size="sm" variant="ghost" data-testid="new-agent-cancel" @click="cancel">Cancel</Button></template>
    <template #head><span /></template>
    <div class="new-agent" data-testid="new-agent">
      <NewAgentReady v-if="made" :made="made" />
      <template v-else>
        <nav class="wsteps" aria-label="Steps">
          <button v-for="(s, i) in steps" :key="s" type="button" :class="stepState(i)" :aria-current="i === draft.step ? 'step' : undefined" :disabled="!draft.kind && i > 0" :data-step="s" @click="go(i)">
            <b><Check v-if="stepState(i) === 'done'" :size="12" /><template v-else>{{ i + 1 }}</template></b>{{ s }}</button>
        </nav>
        <div class="wgrid">
          <div class="min-w-0" :data-current="current">
            <template v-if="current === 'Kind'">
              <h1 class="pt">What kind of agent?</h1>
              <p class="pd">Both are members: people mention them, and each thread with one is a harness session. The difference is where it runs, who gives it work, and who answers for it.</p>
              <div class="opts two" role="radiogroup" aria-label="Kind">
                <button type="button" role="radio" :aria-checked="draft.kind === 'team'" class="opt kind" :class="{ on: draft.kind === 'team', dis: !store.isAdmin }" :aria-disabled="!store.isAdmin" data-kind="team" @click="pickKind('team')">
                  <span class="kh"><Boxes :size="18" aria-hidden="true" /><b>Team agent</b><span class="rad ml-auto" /></span>
                  <ul><li>Anyone in a project can mention it</li><li>Each thread gets its own sandbox on a pool</li><li>Uses the server's models; no keys in the sandbox</li><li>Whoever starts a thread answers its asks</li></ul>
                  <span class="who">{{ store.isAdmin ? "Needs: a pool and a model provider (we'll set them up)" : `Only an admin makes one. Ask ${admins.join(' or ') || 'an admin'}.` }}</span>
                </button>
                <button type="button" role="radio" :aria-checked="draft.kind === 'personal'" class="opt kind" :class="{ on: draft.kind === 'personal' }" data-kind="personal" @click="pickKind('personal')">
                  <span class="kh"><Laptop :size="18" aria-hidden="true" /><b>Personal agent</b><span class="rad ml-auto" /></span>
                  <ul><li>Yours: only you give it work, or anyone in a project you choose</li><li>Runs on your machine with cowork-runner</li><li>Uses your harness and its sign-in</li><li>Its asks always come to you</li></ul>
                  <span class="who">Needs: a machine you can run a command on</span>
                </button>
              </div>
            </template>
            <template v-else-if="current === 'Who it is'">
              <h1 class="pt">Who it is</h1>
              <p v-if="draft.builtIn" class="pd" data-testid="built-in-librarian-note">This is CoWork's built-in librarian: a team agent that keeps a project's library and answers from it. It starts with CoWork's instructions, which you can change. It does nothing until a project's lead turns its library on.</p>
              <p v-else class="pd">This is how people meet it. You can change all of it later; threads already running keep what they started with.</p>
              <Field name="handle" label="Name" v-model="draft.handle" :placeholder="team ? 'reviewer' : 'scribe'" :hint="gaps['Who it is'] && draft.handle.trim() ? gaps['Who it is'] : `People mention it as ${name === 'your agent' ? '@name' : name}.`" />
              <Field name="about" label="About" v-model="draft.about" placeholder="Reviews pull requests for the checkout app" hint="One line, shown in the member list and when someone types @." />
              <Field name="instructions" label="Instructions" v-model="draft.instructions" textarea placeholder="You review code. Be concise, and say what you checked." hint="What it's told at the start of every thread. It pulls channel history itself when it needs it." />
            </template>
            <NewAgentWhere v-else-if="current === 'Where it runs'" :profiles="profiles" :pools="pools" :machines="machines" :handle="name" />
            <NewAgentModels v-else-if="current === 'Models'" :providers="providers" :kinds="kinds" :profiles="profiles" @added="providerAdded" />
            <NewAgentAccess v-else-if="current === 'What it may do'" :reaches="reaches" :you="you" />
            <template v-else>
              <h1 class="pt">Review</h1>
              <p class="pd">This is what {{ name }} will be able to do. It's the same as its page will say afterwards.</p>
              <div v-if="Object.keys(gaps).length" class="need" data-testid="review-needs"><TriangleAlert :size="14" class="i" aria-hidden="true" /><div>A few things are still needed: see the summary.</div></div>
              <div v-else class="good" data-testid="review-ready"><Check :size="14" class="i" aria-hidden="true" />Everything it needs is set up.</div>
            </template>
            <ErrorNote v-if="loadError" :message="loadError" class="mt-3" />
            <ErrorNote v-if="error" :message="error" class="mt-3" data-testid="create-error" />
            <div class="wfoot">
              <Button v-if="draft.step > 0" variant="outline" type="button" data-testid="new-agent-back" @click="go(draft.step - 1)"><ChevronLeft :size="14" />Back</Button>
              <span class="flex-1" />
              <Button v-if="draft.step < steps.length - 1" type="button" :disabled="!canGoOn" data-testid="new-agent-next" @click="go(draft.step + 1)">Next<ChevronRight :size="14" /></Button>
              <Button v-else type="button" :disabled="busy || Object.keys(gaps).length > 0" data-testid="create-agent" @click="create"><Spinner v-if="busy" size="sm" />Create {{ name }}</Button>
            </div>
          </div>
          <NewAgentSummary v-if="draft.kind || draft.step" :lines="lines" :missing="gaps" :name="name" @step="go" />
        </div>
      </template>
    </div>
  </SettingsPage>
</template>
<style>
/* New agent's parts, as the prototype draws them (mockups/cowork/settings.html): steps, choice cards, the summary, inline set-up boxes */
.new-agent .pt { margin: 0 0 4px; font-size: 19px; font-weight: 650; letter-spacing: -0.01em; }
.new-agent .pd { margin: 0 0 18px; max-width: 680px; font-size: 13.5px; color: var(--muted); }
.new-agent .sec { margin: 22px 0 8px; font-size: 13.5px; font-weight: 600; }
.new-agent .wsteps { display: flex; gap: 4px; flex-wrap: wrap; margin: 0 0 20px; }
.new-agent .wsteps button { border: 0; background: none; display: inline-flex; align-items: center; gap: 6px; font-size: 12.5px; color: var(--muted); padding: 4px 10px 4px 4px; border-radius: 999px; cursor: pointer; }
.new-agent .wsteps button b { width: 20px; height: 20px; border-radius: 50%; display: grid; place-items: center; font-size: 11px; font-weight: 600; background: color-mix(in srgb, var(--text) 8%, transparent); }
.new-agent .wsteps button.done b { background: color-mix(in srgb, var(--running) 18%, transparent); color: var(--running-text); }
.new-agent .wsteps button.cur { color: var(--text); background: var(--accent-dim); }
.new-agent .wsteps button.cur b { background: var(--accent); color: #fff; }
.new-agent .wsteps button.warn b { background: color-mix(in srgb, var(--idle) 20%, transparent); color: var(--idle-text); }
.new-agent .wsteps button:disabled { cursor: default; opacity: .6; }
.new-agent .wgrid { display: grid; grid-template-columns: minmax(0, 1fr) 300px; gap: 28px; align-items: start; }
.new-agent .wfoot { display: flex; gap: 8px; margin-top: 22px; padding-top: 16px; border-top: 1px solid var(--border); align-items: center; }
.new-agent .opts { display: grid; gap: 8px; }
.new-agent .opts.two { grid-template-columns: 1fr 1fr; }
.new-agent .opt { display: flex; align-items: flex-start; gap: 10px; padding: 10px 12px; border: 1px solid var(--border); border-radius: var(--radius-btn); background: var(--card-bg); cursor: pointer; font-size: 13.5px; text-align: left; width: 100%; color: var(--text); transition: border-color var(--transition); }
.new-agent .opt:hover { border-color: color-mix(in srgb, var(--text) 25%, var(--border)); }
.new-agent .opt.on { border-color: var(--accent); background: var(--accent-dim); }
.new-agent .opt.dis { opacity: .55; cursor: not-allowed; }
.new-agent .opt .rad { width: 16px; height: 16px; border-radius: 50%; border: 1.5px solid var(--border); flex: none; margin-top: 2px; display: grid; place-items: center; }
.new-agent .opt.on .rad { border-color: var(--accent); }
.new-agent .opt.on .rad::after { content: ""; width: 8px; height: 8px; border-radius: 50%; background: var(--accent); }
.new-agent .opt b { font-weight: 500; }
.new-agent .opt .s { display: block; font-size: 12.5px; color: var(--muted); margin-top: 1px; }
.new-agent .kind { padding: 16px; flex-direction: column; gap: 8px; }
.new-agent .kind .kh { display: flex; align-items: center; gap: 10px; width: 100%; }
.new-agent .kind .kh b { font-size: 15px; font-weight: 600; }
.new-agent .kind ul { margin: 2px 0 0; padding: 0 0 0 16px; color: var(--muted); font-size: 12.5px; list-style: disc; }
.new-agent .kind ul li { margin: 2px 0; }
.new-agent .kind .who { font-size: 12px; color: var(--muted); margin-top: auto; padding-top: 6px; border-top: 1px solid var(--border); width: 100%; }
.new-agent .chip { display: inline-flex; align-items: center; font-size: 11.5px; font-weight: 500; padding: 1px 8px; border-radius: 999px; background: color-mix(in srgb, var(--text) 7%, transparent); color: var(--muted); white-space: nowrap; }
.new-agent .lnk { display: inline-flex; align-items: center; gap: 4px; border: 0; background: none; padding: 0; color: var(--accent-text); font-size: 13px; font-weight: 500; cursor: pointer; text-align: left; }
.new-agent .lnk:hover { text-decoration: underline; }
.new-agent .cmd { display: flex; align-items: center; gap: 8px; border: 1px solid var(--border); border-radius: var(--radius-btn); background: var(--panel-bg); padding: 6px 6px 6px 10px; }
.new-agent .cmd code { flex: 1; background: none; padding: 0; word-break: break-all; font-family: var(--font-mono-stack); font-size: 12px; }
.new-agent .inline-box { border: 1px solid var(--border); border-left: 2px solid var(--accent); border-radius: var(--radius-btn); padding: 14px; background: color-mix(in srgb, var(--accent) 4%, var(--card-bg)); margin: 10px 0; }
.new-agent .need { display: flex; gap: 10px; align-items: flex-start; padding: 12px 14px; border-radius: var(--radius-btn); border: 1px dashed color-mix(in srgb, var(--idle) 55%, transparent); background: color-mix(in srgb, var(--idle) 7%, transparent); font-size: 13px; }
.new-agent .need .i { color: var(--idle-text); margin-top: 2px; flex: none; }
.new-agent .need .lnk.acc { font-size: 13px; }
.new-agent .good { display: flex; gap: 10px; align-items: center; padding: 10px 14px; border-radius: var(--radius-btn); background: color-mix(in srgb, var(--running) 9%, transparent); font-size: 13px; }
.new-agent .good .i { color: var(--running-text); flex: none; }
.new-agent .wait { display: flex; gap: 8px; align-items: center; font-size: 13px; color: var(--muted); margin: 10px 0 0; }
.new-agent .sum { position: sticky; top: 0; border: 1px solid var(--border); border-radius: var(--radius-card); background: var(--card-bg); padding: 14px; }
.new-agent .sum h5 { margin: 0 0 10px; font-size: 13px; font-weight: 600; }
.new-agent .sl { display: grid; grid-template-columns: 18px 1fr; gap: 2px 8px; padding: 7px 0; border-top: 1px solid var(--border); font-size: 12.5px; }
.new-agent .sl .i { color: var(--muted); margin-top: 2px; }
.new-agent .sl .k { color: var(--muted); font-size: 11.5px; }
.new-agent .sl .v { grid-column: 2; overflow-wrap: anywhere; }
.new-agent .sl code { font-family: var(--font-mono-stack); font-size: 12px; background: none; padding: 0; }
.new-agent .sl.miss .i, .new-agent .sl.miss .v { color: var(--idle-text); }
.new-agent .sl.tbd .v { color: var(--muted); font-style: italic; }
.new-agent .pcard { border: 1px solid var(--border); border-radius: var(--radius-card); background: var(--card-bg); margin-bottom: 10px; }
.new-agent .pcard .hd { display: flex; align-items: center; gap: 10px; padding: 12px 16px; border-bottom: 1px solid var(--border); flex-wrap: wrap; min-height: 50px; }
.new-agent .pcard .hd b { font-size: 14px; }
.new-agent .pcard .bd { padding: 4px 16px 10px; }
.new-agent .pcard.off .hd { border-bottom: 0; }
.new-agent .perm { display: grid; grid-template-columns: 24px 120px 1fr; gap: 4px 10px; padding: 10px 0; border-top: 1px solid var(--border); font-size: 13px; align-items: start; }
.new-agent .perm:first-child { border-top: 0; }
.new-agent .perm .i { color: var(--muted); margin-top: 3px; }
.new-agent .perm .k { color: var(--muted); font-size: 12.5px; padding-top: 1px; }
.new-agent .perm .v .s { display: block; font-size: 12px; color: var(--muted); }
.new-agent .perm code { font-family: var(--font-mono-stack); font-size: 12px; background: none; padding: 0; }
.new-agent .card-note { display: flex; gap: 12px; align-items: center; border: 1px solid var(--border); border-radius: var(--radius-card); background: var(--card-bg); padding: 12px 14px; font-size: 13px; }
.new-agent .result { display: grid; gap: 2px; margin: 0 0 12px; padding: 9px 11px; border-radius: var(--radius-btn); font-size: 13px; }
.new-agent .result .h { display: flex; align-items: center; gap: 6px; font-weight: 600; }
.new-agent .result .m { color: var(--muted); }
.new-agent .result.ok { background: color-mix(in srgb, var(--running) 10%, transparent); border: 1px solid color-mix(in srgb, var(--running) 35%, transparent); }
.new-agent .result.ok .h { color: var(--running-text); }
.new-agent .result.bad { background: color-mix(in srgb, var(--error) 10%, transparent); border: 1px solid color-mix(in srgb, var(--error) 35%, transparent); }
.new-agent .result.bad .h { color: var(--error-text); }
.new-agent .hero-done { text-align: center; padding: 30px 10px 10px; }
.new-agent .hero-done .pd { margin-left: auto; margin-right: auto; }
@media (max-width: 1100px) { .new-agent .wgrid { grid-template-columns: minmax(0, 1fr); } .new-agent .sum { position: static; } }
@media (max-width: 639px) {
  .new-agent .opts.two { grid-template-columns: 1fr; }
  .new-agent .wsteps { flex-wrap: nowrap; overflow-x: auto; margin-right: -16px; padding-right: 16px; }
  .new-agent .wsteps button { flex: none; }
  .new-agent .perm { grid-template-columns: 22px 1fr; }
  .new-agent .perm .v { grid-column: 2; }
}
</style>
