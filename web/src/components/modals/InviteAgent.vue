<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { get, post, put, ApiError } from '../../api'
import { store, closeModal, loadBootstrap, openModal } from '../../store'
import { Copy, Check, Hash, Lock } from 'lucide-vue-next'
import AppDialog from '../AppDialog.vue'
import Field from '../FormField.vue'
import StatusDot from '../StatusDot.vue'
import { Button } from '@/components/ui/button'
import { ErrorNote } from '@/components/ui/error-note'
import { Spinner } from '@/components/ui/spinner'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { profileHints, whyNot, type HarnessProfile, type ModelProvider } from '../../modelProviders'

// no model provider yet: Settings › Models, with Add a model provider open over it (closing it leaves you on the list)
const router = useRouter()
function addProvider() { router.push('/settings/models'); openModal('model-provider') }

const handle = ref(''), about = ref(''), instructions = ref(''), harness = ref('opencode acp'), agentFolder = ref('')
// what kind: a personal agent (its owner's runner on their machine) or a team agent (a sandbox per thread on a pool; admins only, it spends the server's models)
const placement = ref<'runner' | 'pool'>('runner'), image = ref('cowork-sandbox-opencode:2.4.1'), model = ref('')
// a team agent: a harness, the model provider its models come from, and one of that provider's models: three choices that can't contradict
const profiles = ref<HarnessProfile[]>([]), providers = ref<ModelProvider[]>([]), profileId = ref('opencode-2.4.1'), providerId = ref('')
const profile = computed(() => profiles.value.find(p => p.id === profileId.value))
const provider = computed(() => providers.value.find(p => String(p.id) === providerId.value))
watch(placement, async p => {
  if (p !== 'pool' || profiles.value.length) return
  try {
    profiles.value = await get<HarnessProfile[]>('/agents/harness-profiles')
    providers.value = (await get<{ providers: ModelProvider[] }>('/settings/models/providers')).providers
    pickProvider()
  } catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' }
})
/** the provider stays when it fits the harness; otherwise the first that does, and its first model */
function pickProvider() {
  if (!profile.value) return
  if (!provider.value || whyNot(profile.value, provider.value)) providerId.value = String(providers.value.find(p => !whyNot(profile.value!, p))?.id ?? '')
}
watch(profileId, pickProvider)
watch(provider, p => { if (p && !p.models.includes(model.value)) model.value = p.models[0] ?? '' })
const error = ref(''), busy = ref(false)
const created = ref<{ agentId: number; handle: string; code?: string; command?: string; teamAgent?: boolean } | null>(null)
const ready = computed(() => !!handle.value.trim() && (placement.value === 'pool'
  ? !!model.value.trim() && !!provider.value && (!profile.value?.ownImage || (!!image.value.trim() && !!harness.value.trim()))
  : !!agentFolder.value.trim()))
const agent = computed(() => store.members.find(m => m.id === created.value?.agentId))
const online = computed(() => !!agent.value?.online)
const picked = ref<number[]>([])
const joined = ref(false)
const copied = ref(false)

async function create() {
  error.value = ''; busy.value = true
  try {
    created.value = await post('/agents', placement.value === 'pool'
      ? { handle: handle.value, about: about.value, instructions: instructions.value, placement: 'pool', harnessProfile: profileId.value, modelProviderId: provider.value!.id, model: model.value,
          ...(profile.value?.ownImage ? { harnessCommand: harness.value, image: image.value } : {}) }
      : { handle: handle.value, about: about.value, instructions: instructions.value, harnessCommand: harness.value, agentFolder: agentFolder.value })
    if (created.value?.teamAgent) await loadBootstrap()
  }
  catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' } finally { busy.value = false }
}
async function newCode() { if (created.value) created.value = await post(`/agents/${created.value.agentId}/code`) }
async function copy() { try { await navigator.clipboard.writeText(created.value!.command ?? ''); copied.value = true } catch { /* http */ } }
async function join() {
  for (const id of picked.value) await put(`/channels/${id}/members/${created.value!.agentId}`)
  await loadBootstrap(); joined.value = true
}
</script>
<template>
  <AppDialog :title="placement === 'pool' ? 'Add a team agent' : 'Invite an agent'" wide @close="closeModal">
    <form v-if="!created" @submit.prevent="create">
      <div v-if="store.isAdmin" class="mb-3">
        <div class="mb-1 text-xs font-medium text-muted">Runs on</div>
        <div class="inline-flex gap-0.5 rounded-btn border border-border p-0.5" role="radiogroup" aria-label="Runs on">
          <button type="button" role="radio" :aria-checked="placement === 'runner'" class="seg" :class="{ on: placement === 'runner' }" data-testid="runs-on-runner" @click="placement = 'runner'">My machine</button>
          <button type="button" role="radio" :aria-checked="placement === 'pool'" class="seg" :class="{ on: placement === 'pool' }" data-testid="runs-on-pool" @click="placement = 'pool'">A pool</button>
        </div>
      </div>
      <p v-if="placement === 'runner'" class="mt-0 text-[13px] text-muted">A personal agent is a harness (like OpenCode) running on a machine you control. It takes part in threads, and each thread is one harness session. You own it: its permission requests come to you.</p>
      <p v-else class="mt-0 text-[13px] text-muted" data-testid="team-agent-explainer">A team agent. Nobody connects it: when someone asks it in a project where it's enabled, a pool starts a sandbox for that thread. It uses the server's models through CoWork's gateway, and whoever started the thread answers its asks.</p>
      <Field name="handle" label="Name" v-model="handle" :placeholder="placement === 'pool' ? 'researcher' : 'reviewer'" hint="People mention it with @name." />
      <Field name="about" label="About" v-model="about" placeholder="Reviews pull requests for the checkout app" />
      <Field name="instructions" label="Instructions" v-model="instructions" textarea placeholder="You review code. Be concise, and say what you checked." />
      <Field v-if="placement === 'runner'" name="harness" label="Harness command" v-model="harness" mono hint="Any harness that speaks ACP: opencode acp, copilot --acp, …" />
      <template v-if="placement === 'pool'">
        <div class="mb-3">
          <div class="mb-1 text-xs font-medium text-muted">Harness</div>
          <div class="grid gap-2" role="radiogroup" aria-label="Harness">
            <label v-for="p in profiles" :key="p.id" class="opt" :class="{ on: profileId === p.id }" :data-testid="`harness-${p.id}`">
              <input v-model="profileId" type="radio" :value="p.id" class="accent-(--accent)" />
              <span><b class="font-medium">{{ p.label }}</b><span class="block text-[12.5px] text-muted">{{ profileHints[p.id] }}</span></span>
            </label>
          </div>
          <p class="m-0 mt-1 text-xs text-muted">Each harness comes with its own sandbox template, at the version CoWork was tested with.</p>
        </div>
        <template v-if="profile?.ownImage">
          <Field name="harness" label="Harness command" v-model="harness" mono hint="Any harness that speaks ACP and OpenAI's chat API: opencode acp, …" />
          <Field name="image" label="Sandbox image" v-model="image" mono hint="What each thread's sandbox starts from: the runner and the harness at a pinned version." />
        </template>
        <div v-if="!providers.length && profiles.length" class="mb-3 rounded-btn border border-dashed border-border px-3 py-2 text-[13px] text-muted" data-testid="no-provider">
          A team agent needs a model provider. <button type="button" class="cursor-pointer border-0 bg-transparent p-0 text-[13px] text-accent-text hover:underline" @click="addProvider">Add one in Settings › Models</button>.
        </div>
        <div v-else class="grid gap-x-3 sm:grid-cols-2">
          <div class="mb-3">
            <div class="mb-1 text-xs font-medium text-muted">Models from</div>
            <Select v-model="providerId">
              <SelectTrigger aria-label="Models from" data-testid="models-from"><SelectValue placeholder="Pick a model provider" /></SelectTrigger>
              <SelectContent>
                <SelectItem v-for="p in providers" :key="p.id" :value="String(p.id)" :disabled="!!(profile && whyNot(profile, p))" :data-provider="p.name">
                  {{ p.name }}<template #detail>{{ (profile && whyNot(profile, p)) || p.kindLabel }}</template>
                </SelectItem>
              </SelectContent>
            </Select>
          </div>
          <div v-if="provider?.models.length" class="mb-3">
            <div class="mb-1 text-xs font-medium text-muted">Model</div>
            <Select v-model="model">
              <SelectTrigger aria-label="Model" class="font-mono text-[12.5px]" data-testid="model"><SelectValue /></SelectTrigger>
              <SelectContent><SelectItem v-for="m in provider.models" :key="m" :value="m" class="font-mono text-[12.5px]">{{ m }}</SelectItem></SelectContent>
            </Select>
            <p class="m-0 mt-1 text-xs text-muted">From the provider's list, as of its last check.</p>
          </div>
          <Field v-else name="model" label="Model" v-model="model" mono hint="The provider hasn't listed its models: type the one it asks for." />
        </div>
      </template>
      <Field v-else name="agentFolder" label="Agent folder" v-model="agentFolder" mono placeholder="/home/alex/src/checkout-app" hint="Where it works on your machine, for threads outside a project." />
      <ErrorNote v-if="error" :message="error" class="mb-3" />
      <div class="flex justify-end"><Button type="submit" data-testid="create-agent" :disabled="busy || !ready"><Spinner v-if="busy" size="sm" />Create agent</Button></div>
    </form>

    <div v-else-if="created.teamAgent" data-testid="team-agent-created">
      <p class="mt-0 flex items-center gap-2 font-semibold"><StatusDot :state="online ? 'online' : 'offline'" /> {{ created.handle }} is a team agent</p>
      <p class="text-[13px] text-muted">Enable it in a project's settings (Add an agent). From then on, mentioning <b>@{{ created.handle }}</b> in that project starts a sandbox for the thread on {{ online ? 'a pool' : 'a pool, once one is connected (Settings › Where agents run › Add a pool)' }}.</p>
      <div class="flex justify-end"><Button @click="closeModal">Close</Button></div>
    </div>

    <template v-else>
      <div v-if="!online">
        <p class="mt-0 text-[13px]">On the machine where <b>{{ created.handle }}</b> should work, run this. The code works once and expires in 10 minutes.</p>
        <div class="flex items-center gap-2 rounded-btn border border-border bg-card-bg p-2"><code class="flex-1 bg-transparent" data-testid="runner-command">{{ created.command }}</code><Button size="sm" variant="outline" @click="copy"><Check v-if="copied" :size="14" /><Copy v-else :size="14" />{{ copied ? 'Copied' : 'Copy' }}</Button></div>
        <p class="mt-3 mb-2 flex items-start gap-2 text-[13px] text-muted"><StatusDot state="waiting" class="mt-1.5" /><span>Waiting for the runner to connect… It stays connected while it runs. Next time, <code>cowork-runner run</code> serves every agent saved on that machine.</span></p>
        <Button size="sm" variant="outline" @click="newCode">Get a new code</Button>
      </div>
      <div v-else>
        <p class="mt-0 flex items-center gap-2 font-semibold" data-testid="agent-connected"><StatusDot state="online" /> {{ agent?.handle }} is connected</p>
        <template v-if="!joined">
          <p class="text-[13px] text-muted">Which channels should {{ agent?.handle }} join?</p>
          <label v-for="c in store.channels" :key="c.id" class="flex cursor-pointer items-center gap-2 py-1 text-[13px]">
            <input type="checkbox" class="size-4 accent-(--accent)" :value="c.id" v-model="picked" :data-pick="c.name" />
            <Lock v-if="c.isPrivate" :size="13" class="text-muted" aria-label="Private" /><Hash v-else :size="13" class="text-muted" aria-hidden="true" />{{ c.name }}
          </label>
          <div class="mt-3 flex justify-end gap-2"><Button variant="outline" @click="closeModal">Skip</Button><Button data-testid="join-channels" @click="join">Add to channels</Button></div>
        </template>
        <template v-else>
          <p class="text-[13px] text-muted">Done. Mention <b>@{{ agent?.handle }}</b> in one of those channels to start a thread with it.</p>
          <div class="flex justify-end"><Button @click="closeModal">Close</Button></div>
        </template>
      </div>
    </template>
  </AppDialog>
</template>
<style scoped>
.opt { display: flex; align-items: flex-start; gap: 10px; padding: 9px 11px; border: 1px solid var(--border); border-radius: var(--radius-btn); background: var(--card-bg); cursor: pointer; font-size: 13.5px; }
.opt input { margin-top: 3px; }
.opt.on { border-color: var(--accent); background: var(--accent-dim); }
.seg { border-radius: 6px; padding: 4px 10px; font-size: 12.5px; color: var(--muted); }
.seg:hover { color: var(--text); }
.seg.on { background: var(--panel-bg); color: var(--text); font-weight: 500; box-shadow: 0 1px 2px rgb(0 0 0 / 0.12); }
</style>
