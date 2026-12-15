<script setup lang="ts">
import { computed } from 'vue'
import { TriangleAlert } from 'lucide-vue-next'
import { cn } from '@/lib/utils'
import { runnerVersionAdvice, runnerVersionFlagged, runnerVersionLine, type RunnerVersion } from '../version'

// A runner's or a pool's version beside the server's (ideas/version-and-updates, decision 7), under its row in Where agents run and in a personal
// agent's activity: "Runner 2 Dec 2026 · 1b7d3e0 · older than the server", and when it's flagged, what that stops and who updates it where.
// noAdvice: the line alone, for a sandbox's runner, whose pool says once per image what to do (Where agents run)
const props = defineProps<{ version: RunnerVersion; host: string | null; owner?: string | null; isYou?: boolean; noAdvice?: boolean; class?: string }>()
const line = computed(() => runnerVersionLine(props.version))
const flagged = computed(() => runnerVersionFlagged(props.version))
const advice = computed(() => props.noAdvice ? null : runnerVersionAdvice(props.version, { host: props.host, owner: props.owner, isYou: props.isYou }))
// the short commit in the line reads in the mono face, as commits do elsewhere
const parts = computed(() => {
  const c = props.version.shortCommit
  const i = c ? line.value.indexOf(c) : -1
  return i < 0 ? { before: line.value, commit: '', after: '' } : { before: line.value.slice(0, i), commit: c!, after: line.value.slice(i + c!.length) }
})
const todo = computed(() => advice.value?.split('cowork-runner') ?? null)
</script>
<template>
  <div :class="cn('grid gap-1.5', props.class)" data-testid="runner-version" :data-compared="version.compared ?? 'unknown'">
    <p class="m-0 flex items-start gap-1.5 text-[12.5px]" :class="flagged ? 'text-idle-text' : 'text-muted'">
      <TriangleAlert v-if="flagged" :size="13" class="mt-[2px] shrink-0" aria-hidden="true" />
      <span>{{ parts.before }}<span v-if="parts.commit" class="font-mono text-[11.5px]">{{ parts.commit }}</span>{{ parts.after }}</span>
    </p>
    <p v-if="todo" class="m-0 flex items-start gap-2 rounded-btn bg-idle/10 px-2.5 py-2 text-[12.5px] text-muted" data-testid="runner-version-advice">
      <TriangleAlert :size="13" class="mt-[3px] shrink-0 text-idle-text" aria-hidden="true" />
      <span><template v-for="(t, i) in todo" :key="i"><code v-if="i > 0" class="font-mono text-[11.5px]">cowork-runner</code>{{ t }}</template></span>
    </p>
  </div>
</template>
