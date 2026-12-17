<script setup lang="ts">
import { onMounted, ref, watch } from 'vue'
import { del, get, post, ApiError } from '../../api'
import { openModal, store } from '../../store'
import { Button } from '@/components/ui/button'
import { ErrorNote } from '@/components/ui/error-note'
import { Spinner } from '@/components/ui/spinner'
import { checkedAgo, isCopilot, ownPlan, worksWith, type HarnessProfile, type ModelProvider } from '../../modelProviders'

// Settings › Models: every model provider the server has, whether it works, which harnesses can use it and who uses it. Keys never
// come back: a provider says only how its key ends. Adding or editing one opens its own dialog, which checks it before saving. Your Copilot plan,
// on this machine is checked like the others and says whose plan it is (decided 17 December 2026, 2A); it has no key to edit.
const providers = ref<ModelProvider[] | null>(null), profiles = ref<HarnessProfile[]>([])
const error = ref(''), checking = ref<number | null>(null)
async function load() {
  try {
    providers.value = (await get<{ providers: ModelProvider[] }>('/settings/models/providers')).providers
    profiles.value = await get<HarnessProfile[]>('/agents/harness-profiles')
  } catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' }
}
onMounted(load)
// back from adding or editing one (its own dialog over this page): read the list again
watch(() => store.modal?.name, (now, before) => { if (before === 'model-provider' && now !== 'model-provider') load() })
async function checkAgain(p: ModelProvider) {
  checking.value = p.id; error.value = ''
  try { await post(`/settings/models/providers/${p.id}/check`); await load() } catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' } finally { checking.value = null }
}
async function remove(p: ModelProvider) {
  error.value = ''
  try { await del(`/settings/models/providers/${p.id}`); await load() } catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' }
}
/** a provider's mark: its first letters (A, O, GH) */
const mark = (p: ModelProvider) => p.kind === 'github-copilot' ? 'GH' : p.kind.endsWith('-compatible') ? '◎' : p.name.trim().charAt(0).toUpperCase()
const copilot = isCopilot
const used = (n: number) => n === 0 ? '' : ` · used by ${n} team agent${n === 1 ? '' : 's'}`
const before = () => providers.value?.find(p => p.fromBefore)
</script>
<template>
  <div data-testid="model-providers">
    <div class="mb-2.5 flex items-start gap-3">
      <p class="m-0 flex-1 text-[13px] text-muted">Team agents reach models only through CoWork's gateway, with a token for their thread. Each team agent uses one of these. The keys stay on the server, encrypted.</p>
      <Button size="sm" data-testid="add-model-provider" @click="openModal('model-provider')">Add a model provider</Button>
    </div>
    <Spinner v-if="!providers && !error" />
    <p v-else-if="providers && !providers.length" class="m-0 rounded-btn border border-dashed border-border px-3 py-4 text-center text-[13px] text-muted" data-testid="no-model-providers">No model provider yet. Team agents need one to answer.</p>
    <div v-for="p in providers ?? []" :key="p.id" class="prov" :data-provider="p.name" data-testid="model-provider">
      <span class="lg" :class="p.kind.startsWith('anthropic') && !p.kind.endsWith('-compatible') && 'anth'">{{ mark(p) }}</span>
      <div class="min-w-0">
        <div class="flex flex-wrap items-center gap-2 text-[14px] font-semibold">
          {{ p.name }}
          <span v-if="p.works === true" class="pill ok" data-testid="provider-works"><span class="dot" />Works</span>
          <span v-else-if="p.works === false" class="pill bad" data-testid="provider-fails"><span class="dot" />Doesn't work</span>
          <span v-else class="pill"><span class="dot" />Not checked</span>
          <span v-if="copilot(p)" class="pill warn" data-testid="provider-own-plan"><span class="dot" />{{ ownPlan(p.account) }}</span>
        </div>
        <div class="meta" data-testid="provider-meta">
          {{ p.kindLabel }}<template v-if="copilot(p)"> · {{ p.copilotSignedIn === false ? "the server's machine isn't signed in to GitHub Copilot" : "signed in with OpenCode on the server's machine" }}</template><template v-if="p.baseUrl"> · <span class="font-mono">{{ p.baseUrl }}</span></template><template v-if="p.keyEnding"> · key ••••{{ p.keyEnding }}</template> · {{ checkedAgo(p.checkedAt) }}<template v-if="p.models.length"> · {{ p.models.length }} models</template>
        </div>
        <ErrorNote v-if="p.keyUnreadable" compact class="mt-1" message="Its key can't be read: this server's key ring was lost or replaced since it was saved. Edit it and enter the key again." />
        <div v-if="p.works === false && p.checkError" class="mt-1 text-[12.5px] text-error-text" data-testid="provider-error">{{ p.checkError }}</div>
        <div class="uses">Works with <span v-for="h in worksWith(p, profiles).yes" :key="h" class="pill">{{ h }}</span><span v-for="n in worksWith(p, profiles).no" :key="n" class="pill dim">{{ n }}</span>{{ used(p.usedBy) }}</div>
      </div>
      <div class="flex shrink-0 gap-1.5">
        <Button variant="ghost" size="sm" :disabled="checking === p.id" data-testid="check-provider" @click="checkAgain(p)"><Spinner v-if="checking === p.id" size="xs" />Check again</Button>
        <Button v-if="!copilot(p)" variant="outline" size="sm" data-testid="edit-provider" @click="openModal('model-provider', { id: p.id })">Edit</Button>
        <Button v-else variant="outline" size="sm" :disabled="p.usedBy > 0" :title="p.usedBy > 0 ? 'Give its team agents another model provider first.' : undefined" data-testid="remove-provider" @click="remove(p)">Remove</Button>
      </div>
    </div>
    <div v-if="before()" class="mt-2 rounded-btn border border-border bg-text/3 px-3 py-2 text-[12.5px] text-muted" data-testid="provider-from-before">
      <b class="font-medium text-text">What happened to the old setting:</b> the one provider set before there were several became <b class="font-medium text-text">{{ before()!.name }}</b> above, and every team agent from then uses it, so nothing stops working.
    </div>
    <ErrorNote v-if="error" :message="error" class="mt-3" />
  </div>
</template>
<style scoped>
.prov { display: grid; grid-template-columns: 32px minmax(0, 1fr) auto; gap: 12px; align-items: start; padding: 11px 12px; border: 1px solid var(--border); border-radius: var(--radius-btn); background: var(--card-bg); margin-bottom: 8px; }
.lg { width: 32px; height: 32px; border-radius: 8px; display: grid; place-items: center; font-size: 12px; font-weight: 600; background: color-mix(in srgb, var(--text) 8%, transparent); color: var(--text); }
.lg.anth { background: color-mix(in srgb, #d97757 22%, transparent); color: #d97757; }
.meta { margin-top: 2px; font-size: 12.5px; color: var(--muted); overflow-wrap: anywhere; }
.uses { margin-top: 6px; display: flex; flex-wrap: wrap; align-items: center; gap: 4px; font-size: 12.5px; color: var(--muted); }
.pill { display: inline-flex; align-items: center; gap: 5px; padding: 1px 8px; border-radius: 999px; font-size: 11.5px; font-weight: 500; color: var(--text); background: color-mix(in srgb, var(--text) 7%, transparent); }
.pill.dim { color: var(--muted); font-weight: 400; }
.pill .dot { width: 6px; height: 6px; border-radius: 50%; background: var(--muted); }
.pill.ok { color: var(--running-text); background: color-mix(in srgb, var(--running) 14%, transparent); }
.pill.ok .dot { background: var(--running); }
.pill.bad { color: var(--error-text); background: color-mix(in srgb, var(--error) 14%, transparent); }
.pill.bad .dot { background: var(--error); }
.pill.warn { color: var(--idle-text); background: color-mix(in srgb, var(--idle) 14%, transparent); }
.pill.warn .dot { background: var(--idle); }
</style>
