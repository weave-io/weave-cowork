<script setup lang="ts">
import { computed, ref } from 'vue'
import { Plus, TriangleAlert } from 'lucide-vue-next'
import { draft } from '../../../newAgent'
import { whyNot, checkedAgo, isCopilot, ownPlan, type HarnessProfile, type ModelProvider, type ProviderKind } from '../../../modelProviders'
import Field from '../../FormField.vue'
import InlineProvider from './InlineProvider.vue'
import { Button } from '@/components/ui/button'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { Term } from '@/components/ui/term'

// New agent › Models, for a team agent (the prototype's step 7): the model provider its calls go to through CoWork's gateway, and one of its models.
// A provider that can't serve the chosen harness is shown greyed, with why. With none yet, or to use another, add one here.
const props = defineProps<{ providers: ModelProvider[]; kinds: ProviderKind[]; profiles: HarnessProfile[] }>()
const emit = defineEmits<{ added: [name: string] }>()
const profile = computed(() => props.profiles.find(p => p.id === draft.profileId))
const provider = computed(() => props.providers.find(p => p.id === draft.providerId))
const adding = ref(false)
const why = (p: ModelProvider) => profile.value ? whyNot(profile.value, p) : null
function pick(p: ModelProvider) {
  if (why(p)) return
  draft.providerId = p.id
  if (!p.models.includes(draft.model)) draft.model = p.models[0] ?? ''
}
function added(name: string) { adding.value = false; emit('added', name) }
</script>
<template>
  <h1 class="pt">Models</h1>
  <p class="pd">A team agent's model calls go through CoWork's gateway to a <Term term="provider">model provider</Term> you add once. The gateway adds the key and counts what each project spends.</p>
  <template v-if="providers.length">
    <h3 class="sec">Models from</h3>
    <div class="opts" role="radiogroup" aria-label="Models from">
      <button v-for="p in providers" :key="p.id" type="button" role="radio" :aria-checked="draft.providerId === p.id" class="opt" :class="{ on: draft.providerId === p.id, dis: !!why(p) }"
        :aria-disabled="!!why(p)" :data-provider="p.name" @click="pick(p)">
        <span class="rad" /><span><b>{{ p.name }}</b> <span class="chip">{{ isCopilot(p) ? 'Your Copilot plan' : p.kindLabel }}</span>
          <span class="s">{{ why(p) ? `${profile?.label} can't use it: ${why(p)}` : `${p.models.length} models${p.keyEnding ? ` · key ending ${p.keyEnding}` : ''}${isCopilot(p) ? ` · ${ownPlan(p.account, true)}` : ''}` }}</span></span>
      </button>
    </div>
    <p v-if="!adding" class="m-0 mt-2"><button type="button" class="lnk" data-testid="add-provider" @click="adding = true"><Plus :size="13" />Add a model provider</button></p>
  </template>
  <template v-else>
    <div class="need" data-testid="no-provider"><TriangleAlert :size="14" class="i" aria-hidden="true" /><div><b class="font-semibold">No model provider yet.</b> Add one here; every team agent can use it.</div></div>
    <div v-if="!adding" class="mt-2.5"><Button size="sm" type="button" data-testid="add-provider" @click="adding = true"><Plus :size="14" />Add a model provider</Button></div>
  </template>
  <InlineProvider v-if="adding" :kinds="kinds" :profiles="profiles" @added="added" @cancel="adding = false" />
  <template v-if="provider && !why(provider)">
    <h3 class="sec">Model</h3>
    <template v-if="provider.models.length">
      <Select v-model="draft.model">
        <SelectTrigger aria-label="Model" class="max-w-[420px] font-mono text-[12.5px]" data-testid="model"><SelectValue placeholder="Pick a model" /></SelectTrigger>
        <SelectContent><SelectItem v-for="m in provider.models" :key="m" :value="m" class="font-mono text-[12.5px]">{{ m }}</SelectItem></SelectContent>
      </Select>
      <p class="m-0 mt-1.5 text-xs text-muted">From {{ provider.name }}'s list, {{ checkedAgo(provider.checkedAt) }}.</p>
    </template>
    <Field v-else name="model" label="Model" v-model="draft.model" mono hint="The provider hasn't listed its models: type the one it asks for." />
  </template>
</template>
