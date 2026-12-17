<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { Check, X } from 'lucide-vue-next'
import { del, get, post, put, ApiError } from '../../api'
import { closeModal, me } from '../../store'
import { useMachineSignIn } from '../../machineSignIn'
import MachineSignInNote from '../settings/MachineSignInNote.vue'
import AppDialog from '../AppDialog.vue'
import Field from '../FormField.vue'
import { Button } from '@/components/ui/button'
import { ErrorNote } from '@/components/ui/error-note'
import { Spinner } from '@/components/ui/spinner'
import { addableKinds, checkSentence, kindHints, type HarnessProfile, type ModelProvider, type ProviderCheck, type ProviderKind } from '../../modelProviders'

// Add (or edit) a model provider, from Settings › Models: its kind, a name, an address when the kind needs one, and its key. CoWork
// checks it (lists its models, sends one tiny message) and saves nothing until a check passes; a failed check says what the provider answered.
// Your Copilot plan, on this machine takes no key: it says whose sign-in the server's machine has first, or how to sign it in.
const props = defineProps<{ id?: number }>()
const kinds = ref<ProviderKind[]>([]), profiles = ref<HarnessProfile[]>([]), editing = ref<ModelProvider | null>(null)
const kind = ref('anthropic'), name = ref(''), baseUrl = ref(''), apiKey = ref('')
const check = ref<ProviderCheck | null>(null), error = ref(''), busy = ref<'' | 'check' | 'save' | 'remove'>('')
onMounted(async () => {
  try {
    const list = await get<{ providers: ModelProvider[]; kinds: ProviderKind[] }>('/settings/models/providers')
    kinds.value = list.kinds; profiles.value = await get<HarnessProfile[]>('/agents/harness-profiles')
    if (props.id != null) {
      editing.value = list.providers.find(p => p.id === props.id) ?? null
      if (editing.value) { kind.value = editing.value.kind; name.value = editing.value.name; baseUrl.value = editing.value.baseUrl }
    }
  } catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' }
})
const theKind = computed(() => kinds.value.find(k => k.id === kind.value))
const offered = computed(() => addableKinds.map(id => kinds.value.find(k => k.id === id)).filter((k): k is ProviderKind => !!k))
const machine = useMachineSignIn(computed(() => editing.value ? undefined : theKind.value))
const { signIn, loading: signInLoading, error: signInError, load: loadSignIn } = machine
const notSignedIn = computed(() => signIn.value?.signedIn === false)
const firstName = computed(() => me.value?.displayName.split(' ')[0] || 'My')
// what was checked: anything changed since means the result is about something else
watch([kind, baseUrl, apiKey], () => { check.value = null })
const ready = computed(() => !!name.value.trim() && !notSignedIn.value && (!theKind.value?.needsAddress || !!baseUrl.value.trim()) && (!theKind.value?.keyRequired || !!apiKey.value.trim() || !!editing.value?.hasKey))
const body = () => ({ kind: kind.value, name: name.value, baseUrl: baseUrl.value, apiKey: apiKey.value || undefined })
// closing it goes back to whatever opened it (Settings › Models), with the list read again
const back = () => closeModal()

async function checkIt() {
  // the machine wasn't signed in: look again for its sign-in before checking anything
  if (notSignedIn.value) { busy.value = 'check'; try { await loadSignIn() } finally { busy.value = '' } return }
  busy.value = 'check'; error.value = ''
  try { check.value = (await post<{ check: ProviderCheck }>(`/settings/models/providers/check${editing.value ? `?providerId=${editing.value.id}` : ''}`, body())).check }
  catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' } finally { busy.value = '' }
}
async function save() {
  busy.value = 'save'; error.value = ''
  try { editing.value ? await put(`/settings/models/providers/${editing.value.id}`, body()) : await post('/settings/models/providers', body()); back() }
  catch (e) {
    // a check that failed while saving: say it as the check says it (nothing was saved)
    if (e instanceof ApiError && e.status === 422) check.value = { works: false, error: e.message, models: [], model: null }
    else error.value = e instanceof ApiError ? e.message : 'Try again.'
  } finally { busy.value = '' }
}
async function remove() {
  busy.value = 'remove'; error.value = ''
  try { await del(`/settings/models/providers/${editing.value!.id}`); back() } catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' } finally { busy.value = '' }
}
</script>
<template>
  <AppDialog :title="editing ? `Edit ${editing.name}` : 'Add a model provider'" description="Settings › Models" wide @close="back">
    <form data-testid="model-provider-dialog" @submit.prevent="save">
      <div v-if="!editing" class="mb-3">
        <div class="mb-1 text-xs font-medium text-muted">Kind</div>
        <div class="grid gap-2 sm:grid-cols-2" role="radiogroup" aria-label="Kind">
          <label v-for="k in offered" :key="k.id" class="opt" :class="{ on: kind === k.id }" :data-kind="k.id">
            <input v-model="kind" type="radio" :value="k.id" class="accent-(--accent)" />
            <span><b class="font-medium">{{ k.label }}</b><span class="block text-[12.5px] text-muted">{{ kindHints[k.id] }}</span></span>
          </label>
        </div>
      </div>
      <MachineSignInNote v-if="signIn || signInLoading" :sign-in="signIn" :loading="signInLoading" />
      <ErrorNote v-if="signInError" :message="signInError" class="mb-3" />
      <div class="grid gap-x-3 sm:grid-cols-2">
        <Field name="providerName" label="Name" v-model="name" :placeholder="kind.endsWith('-compatible') ? 'Own proxy' : signIn ? `${firstName}'s Copilot` : 'Lumen Labs Anthropic'" />
        <Field v-if="theKind?.needsAddress" name="providerUrl" label="Base URL" v-model="baseUrl" mono :placeholder="kind === 'openai-compatible' ? 'https://openrouter.ai/api/v1' : 'https://ai-proxy.example.com'" />
      </div>
      <Field v-if="theKind?.needsKey !== false" name="providerKey" label="API key" v-model="apiKey" type="password" mono autocomplete="off"
        :placeholder="editing?.hasKey ? `Saved (••••${editing.keyEnding ?? ''}). Type a new one to replace it.` : theKind?.keyRequired ? 'sk-…' : 'Optional'"
        hint="Kept encrypted in the server's secrets. Never shown again, never sent to a sandbox." />
      <div v-if="check?.works" class="result ok" data-testid="check-works">
        <span class="h"><Check :size="14" aria-hidden="true" />It works · {{ check.models.length }} models</span>
        <span class="m">{{ checkSentence(check, theKind?.apis ?? [], profiles) }}</span>
      </div>
      <div v-else-if="check" class="result bad" data-testid="check-fails">
        <span class="h"><X :size="14" aria-hidden="true" />It didn't work</span>
        <span class="m">{{ check.error }} Check it, then Check again. Nothing is saved until a check passes.</span>
      </div>
      <ErrorNote v-if="error" :message="error" class="mb-3" />
      <div class="flex items-center justify-end gap-2">
        <Button v-if="editing" type="button" variant="ghost" class="mr-auto text-error-text" :disabled="!!busy || editing.usedBy > 0" :title="editing.usedBy > 0 ? 'Give its team agents another model provider first.' : undefined" data-testid="remove-provider" @click="remove">Remove</Button>
        <Button type="button" variant="ghost" @click="back">Cancel</Button>
        <Button type="button" :variant="(check && !check.works) || notSignedIn ? 'default' : 'outline'" :disabled="!!busy || (!ready && !notSignedIn)" data-testid="check-provider-dialog" @click="checkIt"><Spinner v-if="busy === 'check'" size="xs" />Check again</Button>
        <Button v-if="notSignedIn" type="submit" disabled variant="outline" data-testid="save-provider">Add</Button>
        <Button v-else-if="!check || check.works" type="submit" :disabled="!!busy || !ready" data-testid="save-provider"><Spinner v-if="busy === 'save'" size="xs" />{{ editing ? 'Save' : 'Add' }}</Button>
        <Button v-else type="submit" disabled variant="outline" data-testid="save-provider">{{ editing ? 'Save' : 'Add' }}</Button>
      </div>
    </form>
  </AppDialog>
</template>
<style scoped>
.opt { display: flex; align-items: flex-start; gap: 10px; padding: 9px 11px; border: 1px solid var(--border); border-radius: var(--radius-btn); background: var(--card-bg); cursor: pointer; font-size: 13.5px; }
.opt input { margin-top: 3px; }
.opt.on { border-color: var(--accent); background: var(--accent-dim); }
.result { display: grid; gap: 2px; margin: 0 0 12px; padding: 9px 11px; border-radius: var(--radius-btn); font-size: 13px; }
.result .h { display: flex; align-items: center; gap: 6px; font-weight: 600; }
.result .m { color: var(--muted); }
.result.ok { background: color-mix(in srgb, var(--running) 10%, transparent); border: 1px solid color-mix(in srgb, var(--running) 35%, transparent); }
.result.ok .h { color: var(--running-text); }
.result.bad { background: color-mix(in srgb, var(--error) 10%, transparent); border: 1px solid color-mix(in srgb, var(--error) 35%, transparent); }
.result.bad .h { color: var(--error-text); }
</style>
