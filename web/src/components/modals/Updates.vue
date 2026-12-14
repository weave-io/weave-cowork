<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { ArrowUp, Check, Copy, Minus, Undo2, X } from 'lucide-vue-next'
import { get, ApiError } from '../../api'
import { formatDateTime } from '@/lib/format'
import { useRelativeTime } from '@/composables/use-relative-time'
import { store, closeModal } from '../../store'
import { versionForReport, versionLabel } from '../../version'
import { afterFailure, historyText, stateText, type UpdatesView } from '../../updates'
import AppDialog from '../AppDialog.vue'
import { Button } from '@/components/ui/button'
import { ErrorNote } from '@/components/ui/error-note'
import { Spinner } from '@/components/ui/spinner'

// Updates (admins): which version of CoWork the server runs and since when, which updater updates it, whether it's up to date, and what the
// updater did lately. Every line is something the updater told the server; the server never updates itself (mockups/cowork/updates.html).
const v = ref<UpdatesView | null>(null), error = ref('')
async function load() { try { v.value = await get('/hosting/updates'); error.value = '' } catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' } }
onMounted(load)
watch(() => store.updatesVersion, load)            // the updater reported something new (updates-changed)

const now = useRelativeTime()
const state = computed(() => v.value ? stateText(v.value, now.value) : null)
const day = computed(() => versionLabel(v.value?.version)?.split(' · ')[0] ?? null)
const kind = computed(() => v.value?.state.kind)
const failing = computed(() => v.value?.state.kind === 'failing' ? v.value.state : null)
const tone = computed(() => ({ 'up-to-date': 'ok', behind: 'behind', updating: 'behind', failing: 'bad', off: 'off', none: 'off' } as const)[kind.value ?? 'none'])
const updaterLine = computed(() => {
  const u = v.value?.updater
  if (!u || !u.automatic) return null
  const every = u.everyMinutes ? `every ${u.everyMinutes === 1 ? 'minute' : `${u.everyMinutes} minutes`}` : 'regularly'
  const follows = u.follows ?? 'main'
  return { name: u.name, machine: u.machine, rest: `follows ${follows}: ${every} it updates to ${follows}’s newest commit whose checks passed, and goes back if the new build isn’t healthy.` }
})

const copied = ref<string | null>(null)
async function copy(what: string, text: string) {
  try { await navigator.clipboard.writeText(text); copied.value = what; setTimeout(() => { if (copied.value === what) copied.value = null }, 1500) } catch { /* not allowed on http */ }
}
</script>
<template>
  <AppDialog title="Updates" description="Which version of CoWork this server runs, and what its updater has done." wide @close="closeModal">
    <Spinner v-if="!v && !error" />
    <ErrorNote v-if="error" :message="error" />
    <template v-if="v">
      <section data-testid="updates-version">
        <h3 class="m-0 mb-1.5 text-[11px] font-semibold tracking-[0.05em] text-muted uppercase">This server</h3>
        <div class="flex flex-wrap items-baseline gap-x-2.5 gap-y-1">
          <span class="text-[18px] font-semibold tracking-[-0.01em]">CoWork {{ day ?? 'build without a version' }}</span>
          <span v-if="v.version.shortCommit" class="rounded-[5px] border border-border px-1.5 font-mono text-[12.5px] text-muted">{{ v.version.shortCommit }}</span>
          <Button size="sm" variant="outline" class="h-7 self-center" aria-label="Copy the version" data-testid="updates-copy-version" @click="copy('version', versionForReport(v.version))">
            <Check v-if="copied === 'version'" :size="14" /><Copy v-else :size="14" />{{ copied === 'version' ? 'Copied' : 'Copy' }}
          </Button>
        </div>
        <p v-if="v.version.shortCommit" class="mt-1 mb-0 text-[13px] text-muted">
          Built from commit <span class="font-mono text-[12px]">{{ v.version.shortCommit }}</span><template v-if="day"> of {{ day }}</template><template v-if="v.runningSince"> · running since {{ formatDateTime(v.runningSince, { now }) }}</template>
        </p>
      </section>

      <section class="mt-[18px] border-t border-border pt-3.5" data-testid="updates-updater">
        <h3 class="m-0 mb-1.5 text-[11px] font-semibold tracking-[0.05em] text-muted uppercase">Updater</h3>
        <p v-if="updaterLine" class="mt-0 mb-2 text-[13px] text-muted">{{ updaterLine.name }}<template v-if="updaterLine.machine"> on <b class="font-medium text-text">{{ updaterLine.machine }}</b></template> {{ updaterLine.rest }}</p>
        <div class="state flex items-start gap-2.5 rounded-card border border-border bg-card-bg px-3 py-2.5 text-[13.5px]" :class="tone" :data-state="kind" data-testid="updates-state">
          <span class="mt-0.5 grid w-4 shrink-0 place-items-center" aria-hidden="true">
            <Check v-if="tone === 'ok'" :size="15" />
            <Spinner v-else-if="kind === 'updating'" size="sm" class="text-accent" />
            <ArrowUp v-else-if="tone === 'behind'" :size="15" />
            <X v-else-if="tone === 'bad'" :size="15" />
            <Minus v-else :size="15" />
          </span>
          <div class="min-w-0 flex-1">
            <b class="font-semibold" data-testid="updates-state-title">{{ state!.title }}</b>
            <p v-if="state!.detail" class="mt-0.5 mb-0 text-[12.5px] text-muted">{{ state!.detail }}</p>
            <pre v-if="failing?.last?.output" class="mt-2 mb-0 overflow-x-auto rounded-btn border border-border bg-main-bg px-2.5 py-2 font-mono text-[11.5px] leading-[1.55] break-words whitespace-pre-wrap text-text" data-testid="updates-output">{{ failing.last.output }}</pre>
            <p v-if="failing" class="mt-2 mb-0 text-[12.5px] text-muted">{{ afterFailure(failing.last, v.updater) }}</p>
            <div v-for="cmd in [kind === 'off' ? v.updater?.turnOnCommand : failing ? v.updater?.logsCommand : null].filter(Boolean) as string[]" :key="cmd"
              class="mt-2 flex flex-wrap items-center gap-2 rounded-btn border border-border bg-main-bg px-2 py-1.5">
              <code class="cmd min-w-0 flex-1 basis-56 text-[12px]" data-testid="updates-command">{{ cmd }}</code>
              <Button size="sm" variant="outline" class="h-7" @click="copy('cmd', cmd)"><Check v-if="copied === 'cmd'" :size="14" /><Copy v-else :size="14" />{{ copied === 'cmd' ? 'Copied' : 'Copy' }}</Button>
            </div>
          </div>
        </div>
      </section>

      <section v-if="v.recent.length" class="mt-[18px] border-t border-border pt-3.5" data-testid="updates-recent">
        <h3 class="m-0 mb-1.5 text-[11px] font-semibold tracking-[0.05em] text-muted uppercase">Recent updates</h3>
        <ul class="m-0 list-none p-0">
          <li v-for="(u, i) in v.recent" :key="i" class="grid grid-cols-[16px_minmax(0,1fr)_auto] gap-x-2.5 gap-y-0.5 border-b border-border py-[7px] text-[13px] last:border-b-0" :data-outcome="u.outcome">
            <span class="mt-0.5" :class="{ ok: 'text-running-text', bad: 'text-error-text', back: 'text-idle-text', open: 'text-muted' }[historyText(u).icon]" aria-hidden="true">
              <Check v-if="historyText(u).icon === 'ok'" :size="15" /><X v-else-if="historyText(u).icon === 'bad'" :size="15" /><Undo2 v-else-if="historyText(u).icon === 'back'" :size="15" /><Minus v-else :size="15" />
            </span>
            <span>{{ historyText(u).title }}</span>
            <span class="text-[12px] whitespace-nowrap text-muted">{{ formatDateTime(u.endedAt ?? u.startedAt, { now }) }}</span>
            <span v-if="historyText(u).why" class="col-start-2 col-end-4 text-[12.5px] text-muted">{{ historyText(u).why }}</span>
          </li>
        </ul>
        <p v-if="v.earlier > 0" class="mt-0 mb-0 pt-1.5 text-[12.5px] text-muted">{{ v.earlier }} earlier</p>
      </section>
    </template>
  </AppDialog>
</template>
<style scoped>
.cmd { background: none; padding: 0; }      /* a command to copy, not inline code in a sentence */
.state.ok > span:first-child { color: var(--running-text); }
.state.behind { border-color: color-mix(in srgb, var(--complete) 40%, var(--border)); }
.state.behind > span:first-child { color: var(--complete-text); }
.state.bad { border-color: color-mix(in srgb, var(--error) 45%, var(--border)); }
.state.bad > span:first-child { color: var(--error-text); }
.state.off > span:first-child { color: var(--muted); }
</style>
