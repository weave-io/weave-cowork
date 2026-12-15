<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { ArrowLeft, Lock, MoreHorizontal, Pencil, Plus, Shield, Trash2 } from 'lucide-vue-next'
import { get, post, put, del, ApiError } from '../../api'
import { store, closeModal } from '../../store'
import { confirmAction } from '@/components/ui/confirm'
import { formatWhen } from '@/lib/format'
import AppDialog from '../AppDialog.vue'
import Field from '../FormField.vue'
import MemberAvatar from '../MemberAvatar.vue'
import { Button } from '@/components/ui/button'
import { EmptyState } from '@/components/ui/empty-state'
import { ErrorNote } from '@/components/ui/error-note'
import { Spinner } from '@/components/ui/spinner'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import { shortRef } from '../../services'
import type { ServiceAuthor } from '../../types'

// Server settings › Services (admins): callers that are neither people nor agents, such as checkout-app CI. Each one trusts tokens from an
// OIDC issuer whose claims match, and may post in the channels named here, and nothing else. Its job signs in with its own short-lived token,
// so nothing is stored for it. Recent sign-ins are its posts and the tokens it refused (never the token). Everyone else reads the services
// that may post in channels they can see, and nothing more: no changing them, no Recent sign-ins (a refusal names repositories and refs).
interface Preset { id: string; name: string; issuer: string; issuerPlaceholder: string | null; issuerFixed: boolean; job: string | null; fields: { key: string; claim: string; example: string | null }[] }
interface SignIn { at: number; ok: boolean; channel: string | null; reason: string | null; said: Record<string, string> | null }
interface Service {
  id: number; name: string; preset: string; presetName: string; issuer: string; audience: string; claims: Record<string, string>
  channelIds: number[]; channels: string[]; addedBy: string | null; addedAt: number; recent: SignIn[] | null; job: string | null
}
interface Dialog { canManage: boolean; admins?: string[]; audience?: string; presets: Preset[]; services: Service[] }
const d = ref<Dialog | null>(null), error = ref(''), busy = ref(false)
const step = ref<'list' | 'edit'>('list')
const editing = ref<number | null>(null)
const form = ref({ name: '', preset: 'github-actions', issuer: '', audience: '', claims: {} as Record<string, string>, channelIds: [] as number[] })
async function load() { try { d.value = await get('/services') } catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' } }
onMounted(load)

const labels: Record<string, string> = { repository: 'Repository', ref: 'Ref', workflow: 'Workflow', environment: 'Environment', sub: 'Subject (sub)' }
const preset = computed(() => d.value?.presets.find(p => p.id === form.value.preset) ?? null)
const textChannels = computed(() => store.channels.filter(c => c.kind === 'text'))
const author = (s: Service): ServiceAuthor => ({ id: s.id, kind: 'service', displayName: s.name, removed: false, channelIds: s.channelIds })
const hash = (names: string[]) => names.map(n => `#${n}`).join(', ')
// the presets are the server's data (no issuer is named in the web app): "GitHub Actions, …, or any OIDC issuer"
const presetNames = computed(() => {
  const names = (d.value?.presets ?? []).map(p => /^(A|Any) /.test(p.name) ? p.name[0].toLowerCase() + p.name.slice(1) : p.name)
  return names.length > 1 ? `${names.slice(0, -1).join(', ')}, or ${names[names.length - 1]}` : names.join('')
})
// what goes in the job: the preset's example, with this service's first channel and audience
const job = (s: Service) => (s.job ?? d.value?.presets.find(p => p.id === s.preset)?.job ?? '').replaceAll('{channel}', s.channels[0] ?? 'deploys').replaceAll('{audience}', s.audience)
const admins = computed(() => (d.value?.admins ?? []).join(', ') || 'an admin')
// "run 8813 · main · deploy.yml": what a sign-in's token said about its job
const said = (r: SignIn) => [r.said?.run && `run ${r.said.run}`, r.said?.ref && shortRef(r.said.ref), r.said?.workflow].filter(Boolean).join(' · ')

function add() {
  editing.value = null; error.value = ''
  const first = d.value?.presets[0]
  form.value = { name: '', preset: first?.id ?? 'any', issuer: first?.issuer ?? '', audience: d.value?.audience ?? '', claims: {}, channelIds: [] }
  step.value = 'edit'
}
function change(s: Service) {
  editing.value = s.id; error.value = ''
  form.value = { name: s.name, preset: s.preset, issuer: s.issuer, audience: s.audience, claims: { ...s.claims }, channelIds: [...s.channelIds] }
  step.value = 'edit'
}
function pickPreset(id: unknown) {
  const p = d.value?.presets.find(x => x.id === String(id)); if (!p) return
  form.value.preset = p.id
  if (p.issuerFixed || !form.value.issuer || d.value?.presets.some(x => x.issuer === form.value.issuer)) form.value.issuer = p.issuer
}
function toggle(channelId: number, on: boolean) {
  form.value.channelIds = on ? [...new Set([...form.value.channelIds, channelId])] : form.value.channelIds.filter(c => c !== channelId)
}
async function save() {
  error.value = ''; busy.value = true
  const keys = new Set(preset.value?.fields.map(f => f.key) ?? [])
  const body = { ...form.value, claims: Object.fromEntries(Object.entries(form.value.claims).filter(([k, v]) => keys.has(k) && v.trim())) }
  try {
    if (editing.value == null) await post('/services', body); else await put(`/services/${editing.value}`, body)
    await load(); step.value = 'list'
  } catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' } finally { busy.value = false }
}
async function remove(s: Service) {
  await confirmAction({
    title: `Remove ${s.name}?`, destructive: true, confirmLabel: 'Remove', busyLabel: 'Removing…', errorMessage: `Couldn't remove ${s.name}.`,
    body: 'Its jobs can\'t post any more. What it posted stays, by it.',
    run: async () => { await del(`/services/${s.id}`); await load() },
  })
}
const title = computed(() => step.value === 'list' ? 'Services' : editing.value == null ? 'Add a service' : `Change ${form.value.name || 'service'}`)
const description = computed(() => step.value === 'list'
  ? "Callers that are neither people nor agents: CI jobs, deploy scripts. Each proves who it is with its own OIDC token from an issuer you trust, so CoWork stores no secret for it. A service can post where you allow it, and nothing else; it isn't a member and can't be mentioned or given work."
  : 'Trust tokens from one issuer whose claims match, and say where its posts may go.')
</script>
<template>
  <AppDialog :title="title" :description="description" wide @close="closeModal">
    <Spinner v-if="!d && !error" />
    <template v-if="d && step === 'list'">
      <div class="mb-2 flex items-center gap-2">
        <h3 class="m-0 text-[11px] font-semibold tracking-[0.05em] text-muted uppercase">Services — {{ d.services.length }}</h3>
        <Button v-if="d.canManage" size="sm" variant="outline" class="ml-auto" data-testid="add-service" @click="add"><Plus :size="14" />Add a service</Button>
      </div>
      <p v-if="!d.canManage" class="note" data-testid="services-read-only"><Lock :size="14" class="mt-[2px] shrink-0" aria-hidden="true" /><span><b>Only admins ({{ admins }}) manage services.</b> You can see which ones post in your project's channels.</span></p>
      <EmptyState v-if="!d.services.length" compact bordered title="No services yet" :description="d.canManage ? 'Add your CI\'s deploy job, so it can post in #deploys as itself.' : 'None posts in a channel you can see.'" />
      <section v-for="s in d.services" :key="s.id" class="secbox" :data-service="s.name">
        <h4 class="flex items-center gap-2"><MemberAvatar :member="author(s)" size="xs" /><span class="min-w-0 truncate">{{ s.name }}</span><span class="pill">trusted</span>
          <DropdownMenu v-if="d.canManage">
            <DropdownMenuTrigger as-child><Button variant="toolbar-icon" size="toolbar" class="ml-auto" :aria-label="`More for ${s.name}`" data-testid="service-menu"><MoreHorizontal :size="15" /></Button></DropdownMenuTrigger>
            <DropdownMenuContent align="end">
              <DropdownMenuItem data-testid="change-service" @select="change(s)"><Pencil />Change…</DropdownMenuItem>
              <DropdownMenuItem data-testid="remove-service" @select="remove(s)"><Trash2 />Remove…</DropdownMenuItem>
            </DropdownMenuContent>
          </DropdownMenu>
        </h4>
        <div class="two">
          <div class="min-w-0">
            <p class="m-0 mb-1 text-[12.5px] text-muted"><template v-if="s.preset === 'any'">Trusts tokens where</template><template v-else>Trusts tokens from <b class="font-medium text-text">{{ s.presetName }}</b> (a preset) where</template></p>
            <dl class="claims" data-testid="service-claims"><dt>iss</dt><dd>{{ s.issuer }}</dd><dt>aud</dt><dd>{{ s.audience }}</dd>
              <template v-for="(v, k) in s.claims" :key="k"><dt>{{ k }}</dt><dd>{{ v }}</dd></template></dl>
            <p class="mt-2 mb-0 text-[12.5px]">May post in <b class="font-semibold">{{ hash(s.channels) }}</b>.</p>
          </div>
          <div v-if="job(s)" class="min-w-0">
            <div class="mb-1 text-xs font-medium text-muted">In the job</div>
            <pre class="code">{{ job(s) }}</pre>
            <p class="m-0 mt-1.5 text-xs text-muted">The job asks its runner for a token that lasts minutes; <code>cowork-post</code> sends it. No token is kept in the repository.</p>
          </div>
        </div>
        <template v-if="s.recent">
        <h5>Recent sign-ins</h5>
        <p v-if="!s.recent.length" class="m-0 text-[12.5px] text-muted">None yet.</p>
        <div v-for="(r, i) in s.recent" :key="i" class="signin" :data-ok="r.ok" data-testid="service-sign-in">
          <span class="tm">{{ formatWhen(r.at) }}</span>
          <span class="min-w-0"><span :class="r.ok ? 'text-running-text' : 'text-error-text'">{{ r.ok ? `Posted in #${r.channel}` : `Refused: ${r.reason}` }}</span>
            <span v-if="said(r)" class="block text-muted">{{ said(r) }}</span></span>
        </div>
        </template>
      </section>
      <p v-if="d.canManage" class="note-line"><Shield :size="14" class="shrink-0" aria-hidden="true" /><span>Presets: {{ presetNames }}. A pull request's run carries its own ref, so a service that matches a branch never trusts one.</span></p>
    </template>

    <form v-if="d && step === 'edit'" data-testid="service-form" @submit.prevent="save">
      <Field v-model="form.name" name="name" label="Name" placeholder="checkout-app CI" />
      <div class="mb-3">
        <label class="mb-1 block text-xs font-medium text-muted" for="service-preset">Its tokens come from</label>
        <Select :model-value="form.preset" @update:model-value="pickPreset">
          <SelectTrigger id="service-preset" data-testid="service-preset"><SelectValue /></SelectTrigger>
          <SelectContent><SelectItem v-for="p in d.presets" :key="p.id" :value="p.id">{{ p.name }}</SelectItem></SelectContent>
        </Select>
      </div>
      <Field v-if="!preset?.issuerFixed" v-model="form.issuer" name="issuer" label="Issuer" :placeholder="preset?.issuerPlaceholder ?? 'https://ci.lumen.dev'" hint="Where its tokens come from: CoWork reads its keys from there." mono />
      <p v-else class="mt-0 mb-3 text-[12.5px] text-muted">Issuer <code class="font-mono text-[12px]">{{ preset?.issuer }}</code></p>
      <Field v-model="form.audience" name="audience" label="Audience" hint="The job asks for a token for this address: this server's own." mono />
      <div class="mb-1 text-xs font-medium text-muted">Match these claims (at least one; leave the rest empty)</div>
      <div class="fields">
        <Field v-for="f in preset?.fields ?? []" :key="f.key" :model-value="form.claims[f.key] ?? ''" @update:model-value="form.claims[f.key] = $event"
          :name="`claim-${f.key}`" :label="labels[f.key] ?? f.key" :placeholder="f.example ?? ''" :hint="f.claim === f.key ? undefined : `the token's ${f.claim}`" mono />
      </div>
      <div class="mb-1 text-xs font-medium text-muted">May post in</div>
      <div class="chans" data-testid="service-channels">
        <label v-for="c in textChannels" :key="c.id" class="chan"><input type="checkbox" class="size-4 accent-(--accent)" :checked="form.channelIds.includes(c.id)"
          :data-pick-channel="c.name" @change="toggle(c.id, ($event.target as HTMLInputElement).checked)" />#{{ c.name }}</label>
      </div>
    </form>

    <ErrorNote v-if="error" :message="error" class="mt-3" data-testid="services-error" />
    <template v-if="step === 'edit'" #footer>
      <Button variant="outline" class="mr-auto" @click="step = 'list'; error = ''"><ArrowLeft :size="14" />Back</Button>
      <Button data-testid="save-service" :disabled="busy || !form.name.trim() || !form.channelIds.length" @click="save">{{ editing == null ? 'Add service' : 'Save' }}</Button>
    </template>
  </AppDialog>
</template>
<style scoped>
.secbox { border: 1px solid var(--border); border-radius: var(--radius-card); padding: 12px 14px; margin-bottom: 12px; background: var(--panel-bg); }
.secbox h4 { margin: 0 0 8px; font-size: 14px; font-weight: 600; }
.secbox h5 { margin: 12px 0 2px; font-size: 12.5px; font-weight: 600; }
.pill { display: inline-flex; padding: 0 7px; border-radius: 999px; font-size: 11.5px; font-weight: 500; line-height: 19px; color: var(--running-text); background: color-mix(in srgb, var(--running) 14%, transparent); }
.two { display: grid; grid-template-columns: minmax(0, 1fr) minmax(0, 1fr); gap: 20px; align-items: start; }
.claims { display: grid; grid-template-columns: max-content minmax(0, 1fr); gap: 3px 12px; margin: 4px 0; }
.claims dt { font-family: var(--font-mono-stack); font-size: 12px; color: var(--muted); }
.claims dd { margin: 0; font-family: var(--font-mono-stack); font-size: 12px; overflow-wrap: anywhere; }
pre.code { margin: 0; font-family: var(--font-mono-stack); font-size: 11.5px; line-height: 1.6; background: var(--main-bg); border: 1px solid var(--border); border-radius: var(--radius-btn); padding: 8px 10px; overflow: auto; white-space: pre-wrap; overflow-wrap: anywhere; }
code { font-family: var(--font-mono-stack); font-size: 12px; }
.signin { display: grid; grid-template-columns: 120px minmax(0, 1fr); gap: 8px; padding: 6px 0; border-bottom: 1px solid var(--border); font-size: 12.5px; }
.signin:last-child { border-bottom: 0; }
.signin .tm { color: var(--muted); font-variant-numeric: tabular-nums; }
.note { display: flex; gap: 8px; align-items: flex-start; font-size: 13px; padding: 8px 12px; border-radius: var(--radius-card); background: color-mix(in srgb, var(--text) 4%, transparent); border: 1px solid var(--border); margin: 0 0 12px; color: var(--muted); }
.note b { color: var(--text); font-weight: 600; }
.note-line { font-size: 12.5px; color: var(--muted); display: flex; gap: 8px; align-items: flex-start; margin: 12px 0 0; }
.note-line svg { margin-top: 2px; }
.fields { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); column-gap: 12px; }
.chans { display: flex; flex-wrap: wrap; gap: 6px 14px; margin-bottom: 4px; }
.chan { display: inline-flex; align-items: center; gap: 6px; font-size: 13px; }
@media (max-width: 640px) { .two, .fields { grid-template-columns: minmax(0, 1fr); } .signin { grid-template-columns: 92px minmax(0, 1fr); } }
</style>
