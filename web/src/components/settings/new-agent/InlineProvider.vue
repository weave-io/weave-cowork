<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { Check, X } from 'lucide-vue-next'
import { post, ApiError } from '../../../api'
import Field from '../../FormField.vue'
import MachineSignInNote from '../MachineSignInNote.vue'
import { useMachineSignIn } from '../../../machineSignIn'
import { me } from '../../../store'
import { Button } from '@/components/ui/button'
import { ErrorNote } from '@/components/ui/error-note'
import { Spinner } from '@/components/ui/spinner'
import { addableKinds, checkSentence, kindHints, type HarnessProfile, type ProviderCheck, type ProviderKind } from '../../../modelProviders'

// Add a model provider, inside New agent (the prototype's step 7): the commands Settings › Models sends. "Check and add" checks it first (lists
// its models, sends one tiny message) and adds it only when the check passes; a failed check says what the provider answered, and nothing is saved.
// Your Copilot plan, on this machine takes no key: it says whose sign-in the server's machine has first, or how to sign it in (then Check again).
const props = defineProps<{ kinds: ProviderKind[]; profiles: HarnessProfile[] }>()
const emit = defineEmits<{ added: [name: string]; cancel: [] }>()
const kind = ref('anthropic'), name = ref(''), baseUrl = ref(''), apiKey = ref('')
const check = ref<ProviderCheck | null>(null), error = ref(''), busy = ref(false)
const theKind = computed(() => props.kinds.find(k => k.id === kind.value))
const offered = computed(() => addableKinds.map(id => props.kinds.find(k => k.id === id)).filter((k): k is ProviderKind => !!k))
const machine = useMachineSignIn(theKind)
const { signIn, loading: signInLoading, error: signInError, load: loadSignIn } = machine
const notSignedIn = computed(() => signIn.value?.signedIn === false)
const firstName = computed(() => me.value?.displayName.split(' ')[0] || 'My')
watch([kind, baseUrl, apiKey], () => { check.value = null })
const ready = computed(() => !!name.value.trim() && !notSignedIn.value && (!theKind.value?.needsAddress || !!baseUrl.value.trim()) && (!theKind.value?.keyRequired || !!apiKey.value.trim()))
const body = () => ({ kind: kind.value, name: name.value.trim(), baseUrl: baseUrl.value, apiKey: apiKey.value || undefined })

async function checkAndAdd() {
  busy.value = true; error.value = ''
  try {
    check.value = (await post<{ check: ProviderCheck }>('/settings/models/providers/check', body())).check
    if (!check.value.works) return
    await post('/settings/models/providers', body())
    emit('added', body().name)
  } catch (e) {
    if (e instanceof ApiError && e.status === 422) check.value = { works: false, error: e.message, models: [], model: null }
    else error.value = e instanceof ApiError ? e.message : 'Try again.'
  } finally { busy.value = false }
}
</script>
<template>
  <form class="inline-box" data-testid="inline-provider" @submit.prevent="checkAndAdd">
    <b class="text-[13.5px]">Add a model provider</b>
    <p class="m-0 mt-1 mb-2.5 text-[13px] text-muted">Every team agent can use it. The key is kept on the server, encrypted, and never reaches a sandbox.</p>
    <div class="opts two mb-3" role="radiogroup" aria-label="Kind">
      <button v-for="k in offered" :key="k.id" type="button" role="radio" :aria-checked="kind === k.id" class="opt" :class="{ on: kind === k.id }" :data-kind="k.id" @click="kind = k.id">
        <span class="rad" /><span><b>{{ k.label }}</b><span class="s">{{ kindHints[k.id] }}</span></span>
      </button>
    </div>
    <MachineSignInNote v-if="signIn || signInLoading" :sign-in="signIn" :loading="signInLoading" />
    <ErrorNote v-if="signInError" :message="signInError" class="mb-3" />
    <div class="grid gap-x-3 sm:grid-cols-2">
      <Field name="providerName" label="Name" v-model="name" :placeholder="kind.endsWith('-compatible') ? 'Own proxy' : signIn ? `${firstName}'s Copilot` : 'Lumen Labs Anthropic'" />
      <Field v-if="theKind?.needsAddress" name="providerUrl" label="Base URL" v-model="baseUrl" mono :placeholder="kind === 'openai-compatible' ? 'https://openrouter.ai/api/v1' : 'https://ai-proxy.example.com'" />
    </div>
    <Field v-if="theKind?.needsKey !== false" name="providerKey" label="API key" v-model="apiKey" type="password" mono autocomplete="off" :placeholder="theKind?.keyRequired ? 'sk-…' : 'Optional'"
      hint="Kept encrypted in the server's secrets. Never shown again, never sent to a sandbox." />
    <div v-if="check?.works" class="result ok" data-testid="check-works">
      <span class="h"><Check :size="14" aria-hidden="true" />It works · {{ check.models.length }} models</span>
      <span class="m">{{ checkSentence(check, theKind?.apis ?? [], profiles) }}</span>
    </div>
    <div v-else-if="check" class="result bad" data-testid="check-fails">
      <span class="h"><X :size="14" aria-hidden="true" />It didn't work</span>
      <span class="m">{{ check.error }} Check it, then try again. Nothing is saved until a check passes.</span>
    </div>
    <ErrorNote v-if="error" :message="error" class="mb-3" />
    <div class="flex gap-2">
      <Button v-if="notSignedIn" size="sm" type="button" :disabled="signInLoading" data-testid="check-sign-in-again" @click="loadSignIn()"><Spinner v-if="signInLoading" size="sm" />Check again</Button>
      <Button v-else size="sm" type="submit" :disabled="busy || !ready" data-testid="check-and-add-provider"><Spinner v-if="busy" size="sm" />Check and add</Button>
      <Button size="sm" variant="ghost" type="button" @click="emit('cancel')">Cancel</Button>
    </div>
  </form>
</template>
