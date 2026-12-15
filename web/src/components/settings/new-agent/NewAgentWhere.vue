<script setup lang="ts">
import { computed, watch } from 'vue'
import { TriangleAlert, Check } from 'lucide-vue-next'
import { draft } from '../../../newAgent'
import { profileHints, type HarnessProfile } from '../../../modelProviders'
import Field from '../../FormField.vue'
import StatusDot from '../../StatusDot.vue'
import InlinePool, { type PoolState } from './InlinePool.vue'
import { Term } from '@/components/ui/term'

// New agent › Where it runs (the prototype's step 6, and step 11 for a personal agent). A team agent: its harness, and the pools its threads' sandboxes
// start on, with Add a pool here when none is online. A personal agent: one of your machines that's connected, or another one (its runner connects
// with a one-time code once the agent is made, as before), and the harness command and agent folder there.
const props = defineProps<{ profiles: HarnessProfile[]; pools: PoolState[]; machines: { host: string; agents: string[] }[]; handle: string }>()
const online = computed(() => props.pools.filter(p => p.enrolled && p.online))
const offline = computed(() => props.pools.filter(p => p.enrolled && !p.online))
const profile = computed(() => props.profiles.find(p => p.id === draft.profileId))
// a personal agent: one of your connected machines, unless you picked "another machine"
watch(() => props.machines, ms => { if (draft.machine && !ms.some(m => m.host === draft.machine)) draft.machine = null }, { immediate: true })
</script>
<template>
  <template v-if="draft.kind === 'team'">
    <h1 class="pt">Where it runs</h1>
    <p class="pd">A team agent never runs on anyone's laptop. Each thread gets a fresh <Term term="sandbox">sandbox</Term> with its <Term term="harness">harness</Term> and the thread's workspace, on one of the server's <Term term="pool">pools</Term>.</p>
    <h3 class="sec">Harness</h3>
    <div class="opts" role="radiogroup" aria-label="Harness">
      <button v-for="p in profiles" :key="p.id" type="button" role="radio" :aria-checked="draft.profileId === p.id" class="opt" :class="{ on: draft.profileId === p.id }" :data-testid="`harness-${p.id}`" @click="draft.profileId = p.id">
        <span class="rad" /><span><b>{{ p.label }}</b><span class="s">{{ profileHints[p.id] }}</span></span>
      </button>
    </div>
    <p class="m-0 mt-1.5 text-xs text-muted">Each comes with its own sandbox template, at the version CoWork was tested with.</p>
    <div v-if="profile?.ownImage" class="mt-3">
      <Field name="harness" label="Harness command" v-model="draft.ownHarness" mono hint="Any harness that speaks ACP and OpenAI's chat API: opencode acp, …" />
      <Field name="image" label="Sandbox image" v-model="draft.image" mono hint="What each thread's sandbox starts from: the runner and the harness at a pinned version." />
    </div>
    <h3 class="sec">Pool</h3>
    <template v-if="online.length">
      <div class="good" data-testid="pools-online"><Check :size="14" class="i" aria-hidden="true" />
        <span v-if="online.length === 1"><b class="font-semibold">{{ online[0]!.name }}</b> is online with {{ online[0]!.slots - online[0]!.busy }} of {{ online[0]!.slots }} slots free. Each of {{ handle }}'s threads gets a sandbox on it.</span>
        <span v-else>{{ online.length }} pools online. Each of {{ handle }}'s threads gets a sandbox on whichever has a free slot.</span></div>
      <p v-if="offline.length" class="m-0 mt-2 text-[13px] text-muted">{{ offline.map(p => p.name).join(', ') }} {{ offline.length === 1 ? 'is' : 'are' }} offline; new threads go elsewhere.</p>
    </template>
    <div v-else class="need" data-testid="no-pool"><TriangleAlert :size="14" class="i" aria-hidden="true" />
      <div><b class="font-semibold">No <Term term="pool">pool</Term> {{ offline.length ? 'online' : 'yet' }}.</b> A pool is a machine that starts a sandbox for each thread. Team agents need at least one; every team agent shares it. Add it now and we'll wait here for it.</div></div>
    <InlinePool :pools="pools" :prominent="!online.length" />
  </template>

  <template v-else>
    <h1 class="pt">Where it runs</h1>
    <p class="pd">A personal agent runs on your <Term term="machine">machine</Term>: cowork-runner starts its <Term term="harness">harness</Term> there for each thread. It connects out, so your machine doesn't need to be reachable.</p>
    <h3 class="sec">Machine</h3>
    <div v-if="machines.length" class="opts" role="radiogroup" aria-label="Machine">
      <button v-for="m in machines" :key="m.host" type="button" role="radio" :aria-checked="draft.machine === m.host" class="opt" :class="{ on: draft.machine === m.host }" :data-machine="m.host" @click="draft.machine = m.host">
        <span class="rad" /><span><b>{{ m.host }}</b> <span class="ml-1 inline-flex items-center gap-1 text-xs text-running-text"><StatusDot state="online" />online</span>
          <span class="s">Already runs {{ m.agents.map(a => `@${a}`).join(', ') }}. Once {{ handle }} is made, run one command there to add it.</span></span>
      </button>
      <button type="button" role="radio" :aria-checked="draft.machine === null" class="opt" :class="{ on: draft.machine === null }" data-machine="another" @click="draft.machine = null">
        <span class="rad" /><span><b>Another machine</b><span class="s">Run one command there once it's made.</span></span>
      </button>
    </div>
    <div v-else class="need" data-testid="no-machine"><TriangleAlert :size="14" class="i" aria-hidden="true" />
      <div>No machine of yours is connected yet. Once {{ handle }} is made, you run one command on the machine where it should work: install cowork-runner there first.</div></div>
    <h3 class="sec">On that machine</h3>
    <Field name="harness" label="Harness command" v-model="draft.harnessCommand" mono hint="Any harness that speaks ACP: opencode acp, copilot --acp, …" />
    <Field name="agentFolder" label="Agent folder" v-model="draft.agentFolder" mono placeholder="/home/alex/src/checkout-app" hint="Where it works for threads outside a project. In a project, each thread gets its own workspace." />
  </template>
</template>
