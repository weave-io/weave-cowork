<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { ChevronRight, Menu, Zap } from 'lucide-vue-next'
import { get, ApiError } from '../../api'
import { store } from '../../store'
import { isPhone, navOpen } from '../../layout'
import { runOutcome, runPill, runRows, type RunView } from '../../automations'
import { formatTime } from '@/lib/format'
import { Button } from '@/components/ui/button'
import { Spinner } from '@/components/ui/spinner'
import { ErrorNote } from '@/components/ui/error-note'

// Runs of an automation (the prototype's step 8): every run is kept 90 days, with what started it and what came of it. Grouped, skipped by the
// hourly limit (folded into one row when one follows another), skipped because one of its own runs posted it, failed. Everyone in the project
// reads them.
const props = defineProps<{ projectId: number; automationId: number }>()
const router = useRouter()
const project = computed(() => store.projects.find(p => p.id === props.projectId) ?? null)
const data = ref<{ automation: { id: number; name: string; state: string }; canManage: boolean; runs: RunView[] } | null>(null)
const error = ref(''), filter = ref<'all' | 'running' | 'failed' | 'skipped' | 'grouped'>('all')
async function load() {
  try { data.value = await get(`/projects/${props.projectId}/automations/${props.automationId}/runs`) }
  catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' }
}
onMounted(load)
watch(() => store.automationsVersion, load)

const week = computed(() => (data.value?.runs ?? []).filter(r => r.startedAt >= Date.now() - 7 * 86_400_000 && r.state !== 'grouped' && r.state !== 'skipped').length)
const count = (s: string) => (data.value?.runs ?? []).filter(r => r.state === s).length
const rows = computed(() => runRows((data.value?.runs ?? []).filter(r => filter.value === 'all' || r.state === filter.value)))
const open = (n: number) => router.push(`/p/${props.projectId}/automations/${props.automationId}/runs/${n}`)
const when = (at: number) => { const d = new Date(at), today = new Date().toDateString() === d.toDateString(); return `${today ? 'Today' : d.toLocaleDateString([], { weekday: 'short', day: 'numeric', month: 'short' })} ${formatTime(at)}` }
</script>

<template>
  <div class="flex min-h-0 min-w-0 flex-1 flex-col" data-testid="automation-runs">
    <header class="flex h-[52px] shrink-0 items-center gap-2 border-b border-border px-3 sm:px-4">
      <Button v-if="isPhone" variant="toolbar-icon" size="toolbar-lg" aria-label="Open menu" @click="navOpen = true"><Menu :size="18" /></Button>
      <span class="truncate text-[13.5px] text-muted max-lg:hidden">{{ project?.name }}</span><ChevronRight :size="14" class="shrink-0 text-muted max-lg:hidden" aria-hidden="true" />
      <RouterLink :to="`/p/${projectId}/automations`" class="text-[13.5px] text-muted no-underline hover:text-text max-md:hidden">Automations</RouterLink><ChevronRight :size="14" class="shrink-0 text-muted max-md:hidden" aria-hidden="true" />
      <RouterLink :to="`/p/${projectId}/automations/${automationId}`" class="min-w-0 truncate text-[13.5px] text-muted no-underline hover:text-text max-sm:hidden">{{ data?.automation.name }}</RouterLink><ChevronRight :size="14" class="shrink-0 text-muted max-sm:hidden" aria-hidden="true" />
      <Zap :size="15" class="shrink-0 text-muted" aria-hidden="true" /><h2 class="m-0 text-[14px] font-medium">Runs</h2>
    </header>
    <div class="thin-scrollbar min-h-0 flex-1 overflow-auto px-3 py-5 sm:px-6">
      <ErrorNote v-if="error" :message="error" />
      <Spinner v-else-if="!data" />
      <div v-else class="mx-auto max-w-[1000px]">
        <h1 class="m-0 text-[17px] font-semibold">Runs of {{ data.automation.name }}</h1>
        <p class="mt-1 mb-4 text-[13.5px] text-muted">{{ week }} this week. Every run keeps what started it, each step and what came of it. Kept for 90 days.</p>
        <div class="mb-3 flex flex-wrap gap-1.5" role="tablist" aria-label="Show">
          <button v-for="f in (['all', 'running', 'failed', 'skipped', 'grouped'] as const)" :key="f" type="button" role="tab" class="tab" :aria-selected="filter === f" :data-filter="f" @click="filter = f">
            {{ f === 'all' ? 'All' : f[0].toUpperCase() + f.slice(1) }} {{ f === 'all' ? data.runs.length : count(f) }}</button>
        </div>
        <p v-if="!rows.length" class="text-[13px] text-muted" data-testid="runs-empty">{{ data.runs.length ? 'No runs like that.' : 'No runs yet. It runs when a post matches.' }}</p>
        <div v-else class="rlist" data-testid="run-list">
          <template v-for="row in rows" :key="row.kind === 'run' ? row.run.n : `s${row.runs[0].n}`">
            <button v-if="row.kind === 'run'" type="button" class="rrow" :data-run="row.run.n" :data-state="row.run.state" @click="open(row.run.n)">
              <span class="num">#{{ row.run.n }}</span>
              <span class="min-w-0 flex-1">
                <span class="block truncate text-[13.5px] text-text">{{ row.run.cause === 'schedule' ? 'Its schedule' : row.run.cause === 'webhook' ? `A delivery to its webhook${row.run.key ? ` · ${row.run.key}` : ''}` : `${row.run.trigger?.author ?? 'A post'} · ${row.run.trigger?.excerpt ?? 'deleted'}` }}</span>
                <span class="block truncate text-[12.5px]" :class="row.run.state === 'failed' ? 'text-error-text' : 'text-muted'" data-testid="run-outcome">{{ runOutcome(row.run) }}</span>
              </span>
              <span class="shrink-0 text-right"><span class="pill" :class="row.run.state" data-testid="run-state">{{ runPill(row.run.state) }}</span><span class="block text-[12px] text-muted">{{ when(row.run.startedAt) }}</span></span>
            </button>
            <button v-else type="button" class="rrow" :data-run="row.runs[0].n" data-state="skipped" data-testid="runs-skipped" @click="open(row.runs[0].n)">
              <span class="num">#{{ row.runs[row.runs.length - 1].n }}–{{ row.runs[0].n }}</span>
              <span class="min-w-0 flex-1">
                <span class="block truncate text-[13.5px] text-text">{{ row.runs.length }} posts in {{ Math.max(1, Math.round((row.runs[0].startedAt - row.runs[row.runs.length - 1].startedAt) / 60000)) }} min</span>
                <span class="block truncate text-[12.5px] text-muted">{{ row.runs.length }} skipped: the hourly limit</span>
              </span>
              <span class="shrink-0 text-right"><span class="pill skipped">skipped</span><span class="block text-[12px] text-muted">{{ when(row.runs[0].startedAt) }}</span></span>
            </button>
          </template>
        </div>
      </div>
    </div>
  </div>
</template>

<style scoped>
.tab { font-size: 12.5px; padding: 2px 10px; border-radius: 999px; border: 1px solid var(--border); background: none; color: var(--muted); cursor: pointer; }
.tab[aria-selected="true"] { background: color-mix(in srgb, var(--text) 8%, transparent); color: var(--text); font-weight: 500; }
.rlist { border: 1px solid var(--border); border-radius: var(--radius-card); background: var(--panel-bg); overflow: hidden; }
.rrow { display: flex; width: 100%; gap: 12px; align-items: center; padding: 10px 14px; border: 0; background: none; text-align: left; cursor: pointer; }
.rrow + .rrow { border-top: 1px solid var(--border); }
.rrow:hover { background: color-mix(in srgb, var(--text) 4%, transparent); }
.num { width: 52px; flex: none; font-size: 12.5px; color: var(--muted); font-variant-numeric: tabular-nums; }
.pill { display: inline-flex; padding: 0 7px; border-radius: 999px; font-size: 11.5px; font-weight: 500; line-height: 19px; }
.pill.finished { color: var(--complete-text, var(--accent-text)); background: color-mix(in srgb, var(--complete, var(--accent)) 14%, transparent); }
.pill.running { color: var(--running-text); background: color-mix(in srgb, var(--running) 14%, transparent); }
.pill.failed { color: var(--error-text); background: color-mix(in srgb, var(--error) 14%, transparent); }
.pill.skipped { color: var(--muted); background: color-mix(in srgb, var(--text) 8%, transparent); }
.pill.grouped { color: var(--accent-text); background: var(--accent-dim); }
</style>
