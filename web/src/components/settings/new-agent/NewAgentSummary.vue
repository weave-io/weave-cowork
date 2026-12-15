<script setup lang="ts">
import { computed } from 'vue'
import { Boxes, Laptop, Server, SquareTerminal, Cpu, Users, MessageSquare, GitBranch, Coins, TriangleAlert, Check } from 'lucide-vue-next'
import { draft, stepsFor, type StepName, type SummaryLine } from '../../../newAgent'

// "How @reviewer will work" (the prototype's summary beside New agent's steps): what the agent will be able to do, before it exists. Anything still
// missing is in amber, with a link to its step.
const props = defineProps<{ lines: SummaryLine[]; missing: Partial<Record<StepName, string>>; name: string }>()
const emit = defineEmits<{ step: [i: number] }>()
const icons = { kind: Boxes, runs: Server, harness: SquareTerminal, models: Cpu, takesWorkFrom: Users, asks: MessageSquare, standing: GitBranch, spends: Coins }
const icon = (l: SummaryLine) => l.key === 'kind' && draft.kind === 'personal' ? Laptop : icons[l.key]
const fixes = computed(() => (Object.entries(props.missing) as [StepName, string][]).filter(([k]) => k !== 'Kind'))
</script>
<template>
  <aside class="sum" aria-label="What this agent will be able to do" data-testid="new-agent-summary">
    <h5>How {{ name }} will work</h5>
    <div v-for="l in lines" :key="l.key" class="sl" :class="l.state" :data-line="l.key" :data-state="l.state || 'set'">
      <component :is="icon(l)" :size="14" class="i" aria-hidden="true" /><span class="k">{{ l.label }}</span>
      <span class="v"><code v-if="l.mono">{{ l.value }}</code><template v-else>{{ l.value }}</template></span>
    </div>
    <div v-if="fixes.length" class="need mt-2.5" data-testid="still-needed"><TriangleAlert :size="14" class="i" aria-hidden="true" />
      <div><b class="font-semibold">Still needed</b>
        <div v-for="[k, v] in fixes" :key="k"><button type="button" class="lnk acc" :data-fix="k" @click="emit('step', stepsFor(draft.kind).indexOf(k))">{{ v }}</button></div></div>
    </div>
    <div v-else-if="draft.kind" class="good mt-2.5" data-testid="ready-to-create"><Check :size="14" class="i" aria-hidden="true" />Ready to create</div>
  </aside>
</template>
