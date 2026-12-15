<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref } from 'vue'
import { Check, ChevronLeft, Copy, FileArchive, Info, KeyRound, MoreHorizontal, Plus, Puzzle, Trash2, Upload, X } from 'lucide-vue-next'
import { get, del, post, upload, ApiError } from '../../api'
import { confirmAction } from '@/components/ui/confirm'
import CanvasKindIcon from '../canvas/CanvasKindIcon.vue'
import { Button } from '@/components/ui/button'
import { ErrorNote } from '@/components/ui/error-note'
import { Spinner } from '@/components/ui/spinner'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import { formatDate } from '@/lib/format'
import { type PackageDeclares, packageRows } from './connection-packages'

// Connections → Packages (mockups/cowork/connection-packages.html, step 1): the connection packages this server has. Each declares one kind of
// service: how CoWork connects to it as the company, what its resources are and how a call names one. Linear's ships with CoWork; an admin
// installs others from a .zip after seeing what its connection.json declares (Install connection package), and removes them while nothing is
// connected through them (Remove connection package). No package code runs on the server. A package for a service with no MCP server brings
// its own process, a connection service (ledger-service): installing it gives a one-time code the service enrols with, like a pool, and its
// row says whether it has connected, is online or is offline.
interface ServiceState { name: string; status: 'waiting' | 'online' | 'offline'; since: number | null; host: string | null; codeExpires: number | null }
interface Row { package: PackageDeclares; installedBy: string | null; installedAt: number | null; connections: number; service: ServiceState | null }
interface ServiceCode { name: string; code: string; expiresInMinutes: number; server: string }
interface Checked { package: PackageDeclares; files: number; size: number; manifest: string }
const emit = defineEmits<{ installed: [title: string] }>()
const list = ref<Row[] | null>(null), error = ref('')
const installing = ref<null | { file: File | null; checked: Checked | null; problems: string[]; error: string; busy: boolean }>(null)
const justInstalled = ref<string | null>(null), dragging = ref(false)
const input = ref<HTMLInputElement | null>(null)

async function load() { try { list.value = await get('/connection-packages') } catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' } }
// a service's state changes without anyone here doing anything (it connects, it drops): read the list again every few seconds while one has a service
const poll = setInterval(() => { if (!installing.value && list.value?.some(r => r.service)) void load() }, 4000)
onMounted(load)
onUnmounted(() => clearInterval(poll))

// the one-time code a service package's service enrols with: shown once, after the install or when an admin asks for a new one
const code = ref<(ServiceCode & { packageId: string }) | null>(null), copiedCode = ref(false)
async function newCode(r: Row) {
  try { code.value = { ...(await post<ServiceCode>(`/connection-packages/${r.package.id}/code`, {})), packageId: r.package.id }; copiedCode.value = false }
  catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' }
}
async function copyCode() {
  if (!code.value) return
  try { await navigator.clipboard.writeText(code.value.code) } catch { /* no clipboard: the code is on screen */ }
  copiedCode.value = true; setTimeout(() => { copiedCode.value = false }, 1600)
}
const time = (ms: number) => new Date(ms).toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' })
const serviceLine = (s: ServiceState) => s.status === 'online' ? `${s.name} online${s.host ? ` · on ${s.host}` : ''}`
  : s.status === 'offline' ? `${s.name} offline${s.since ? ` since ${time(s.since)}` : ''}` : `waiting for ${s.name}`

const fresh = computed(() => list.value?.find(r => r.package.id === justInstalled.value) ?? null)
const size = (b: number) => b < 1024 ? `${b} B` : `${Math.max(1, Math.round(b / 1024))} KB`
const through = (p: PackageDeclares) => `Through ${p.service ? `${p.service}, its own process` : p.reaches.join(' and ')} · a resource is a ${p.resource.one}`

function startInstall() { justInstalled.value = null; installing.value = { file: null, checked: null, problems: [], error: '', busy: false } }
/** what CoWork reads from the package, checked as installing would; nothing is installed yet */
async function pick(file: File | null | undefined) {
  if (!file || !installing.value) return
  installing.value = { file, checked: null, problems: [], error: '', busy: true }
  try { installing.value.checked = await upload<Checked>('/connection-packages/check', file, file.name) }
  catch (e) { installing.value.error = e instanceof ApiError ? e.message : 'Try again.'; installing.value.problems = e instanceof ApiError ? e.problems : [] }
  finally { installing.value.busy = false }
}
function dropped(e: DragEvent) { dragging.value = false; void pick(e.dataTransfer?.files?.[0]) }
async function install() {
  const i = installing.value; if (!i?.file || !i.checked) return
  i.busy = true; i.error = ''
  try {
    const r = await upload<{ service: ServiceCode | null }>('/connection-packages', i.file, i.file.name)
    justInstalled.value = i.checked.package.id; installing.value = null
    code.value = r?.service ? { ...r.service, packageId: i.checked.package.id } : null; copiedCode.value = false
    await load()
    emit('installed', fresh.value?.package.title ?? '')
  }
  catch (e) { i.error = e instanceof ApiError ? e.message : 'Try again.'; i.problems = e instanceof ApiError ? e.problems : [] }
  finally { if (installing.value) installing.value.busy = false }
}
async function remove(r: Row) {
  const p = r.package
  await confirmAction({
    title: `Remove ${p.title}?`, destructive: true, confirmLabel: `Remove ${p.title}`, busyLabel: 'Removing…', errorMessage: `Couldn't remove ${p.title}.`,
    body: `${p.title} leaves Connect a service. Its set-up stays, so installing it again brings it back as it was.`,
    run: async () => { await del(`/connection-packages/${p.id}`); if (justInstalled.value === p.id) justInstalled.value = null; await load() },
  })
}
</script>
<template>
  <div data-testid="connection-packages-tab">
    <template v-if="!installing">
      <Spinner v-if="!list && !error" />
      <template v-if="list">
        <p v-if="fresh" class="okline" data-testid="package-installed"><Check :size="15" class="mt-[2px] shrink-0 text-running-text" aria-hidden="true" /><span><b>{{ fresh.package.title }} is installed.</b> <span>{{ fresh.service ? `Start ${fresh.service.name} with its one-time code, then connect it in Connections.` : 'Connect it in Connections, then leads can give their projects parts of it.' }}</span></span></p>
        <div v-if="code" class="codebox" data-testid="connection-service-code" :data-package="code.packageId">
          <div class="flex items-center gap-2 text-[13px] font-semibold"><KeyRound :size="14" class="text-muted" aria-hidden="true" />Start {{ code.name }} with this one-time code</div>
          <div class="mt-2 flex flex-wrap items-center gap-2">
            <code class="code" data-testid="connection-service-code-value">{{ code.code }}</code>
            <Button size="sm" variant="outline" :aria-label="copiedCode ? 'Code copied' : 'Copy the code'" @click="copyCode"><Check v-if="copiedCode" :size="14" class="text-running-text" /><Copy v-else :size="14" />{{ copiedCode ? 'Copied' : 'Copy' }}</Button>
          </div>
          <p class="m-0 mt-2 text-[12.5px] text-muted">Give it this server's address, <span class="font-mono text-text">{{ code.server }}</span>, and the code. It works once, for {{ code.expiresInMinutes }} minutes; then {{ code.name }} keeps a token of its own, and its own credential for what it reaches.</p>
        </div>
        <div class="mb-1 flex items-center gap-2">
          <h3 class="m-0 text-[11px] font-semibold tracking-[0.05em] text-muted uppercase">Connection packages — {{ list.length }}</h3>
          <Button size="sm" variant="outline" class="ml-auto" data-testid="install-connection-package" @click="startInstall"><Plus :size="14" />Install a package</Button>
        </div>
        <ul class="conns" data-testid="connection-packages">
          <li v-for="r in list" :key="r.package.id" :class="r.package.id === justInstalled && 'fresh'" :data-package="r.package.id">
            <span class="icon"><CanvasKindIcon :icon="r.package.icon" :fallback="Puzzle" :size="15" /></span>
            <div class="min-w-0 flex-1">
              <div class="flex flex-wrap items-center gap-x-2 gap-y-1 text-[13.5px]">
                <b class="font-semibold">{{ r.package.title }}</b><span class="font-mono text-[11.5px] text-muted">{{ r.package.version }}</span>
                <span v-if="r.package.shipsWithCoWork" class="pill">Ships with CoWork</span><span v-else-if="r.package.publisher" class="pill">by {{ r.package.publisher }}</span>
              </div>
              <div class="l2">{{ through(r.package) }}</div>
              <div v-if="r.service" class="l2 flex items-center gap-1.5" :class="r.service.status === 'online' ? 'text-running-text' : 'text-idle-text'" data-testid="connection-service" :data-status="r.service.status">
                <span v-if="r.service.status === 'online'" class="size-2 shrink-0 rounded-full bg-running" aria-hidden="true" /><span v-else class="size-2 shrink-0 rounded-full border-[1.5px] border-idle" aria-hidden="true" />{{ serviceLine(r.service) }}</div>
              <div class="l2" data-testid="package-from">{{ r.package.shipsWithCoWork ? '' : `Installed by ${r.installedBy ?? 'an admin'}${r.installedAt ? ` on ${formatDate(r.installedAt)}` : ''} · ` }}{{ r.connections === 0 ? 'not connected' : r.connections === 1 ? '1 connection' : `${r.connections} connections` }}</div>
            </div>
            <DropdownMenu>
              <DropdownMenuTrigger as-child>
                <Button variant="toolbar-icon" size="toolbar" :aria-label="`More for ${r.package.title}`" :data-testid="`connection-package-menu-${r.package.id}`"><MoreHorizontal :size="15" /></Button>
              </DropdownMenuTrigger>
              <DropdownMenuContent align="end" class="w-64">
                <DropdownMenuItem v-if="r.service" :data-testid="`connection-service-code-${r.package.id}`" @select="newCode(r)"><KeyRound />New code for {{ r.service.name }}</DropdownMenuItem>
                <template v-if="r.package.shipsWithCoWork">
                  <DropdownMenuItem disabled><Trash2 />Remove</DropdownMenuItem>
                  <p class="m-0 px-2 pt-0.5 pb-1.5 text-[12px] text-muted">Ships with CoWork, so it stays.</p>
                </template>
                <template v-else-if="r.connections > 0">
                  <DropdownMenuItem disabled><Trash2 />Remove {{ r.package.title }}</DropdownMenuItem>
                  <p class="m-0 px-2 pt-0.5 pb-1.5 text-[12px] text-muted">It's connected. Disconnect it in Connections first.</p>
                </template>
                <DropdownMenuItem v-else variant="destructive" :data-testid="`remove-connection-package-${r.package.id}`" @select="remove(r)"><Trash2 />Remove {{ r.package.title }}…</DropdownMenuItem>
              </DropdownMenuContent>
            </DropdownMenu>
          </li>
        </ul>
        <p class="note-line"><Puzzle :size="14" class="shrink-0" aria-hidden="true" /><span>A package declares one kind of service: how CoWork connects to it as the company, what its resources are, and how a call names one. No package code runs on this server. A service without an MCP server brings its own process, a connection service, which connects out to CoWork like a pool.</span></p>
      </template>
      <ErrorNote v-if="error" :message="error" class="mt-3" />
    </template>

    <template v-else>
      <template v-if="!installing.checked">
        <div class="drop" :class="dragging && 'over'" data-testid="connection-package-drop" @dragover.prevent="dragging = true" @dragleave="dragging = false" @drop.prevent="dropped">
          <Spinner v-if="installing.busy" />
          <template v-else>
            <Upload :size="22" class="text-muted" aria-hidden="true" />
            <b>Drop a connection package here</b><span class="text-[12.5px] text-muted">A .zip with connection.json at its root, up to 1 MB</span>
            <Button variant="outline" data-testid="choose-connection-zip" @click="input?.click()"><FileArchive :size="14" />Choose a .zip…</Button>
            <input ref="input" type="file" accept=".zip,application/zip" class="hidden" data-testid="connection-package-file" @change="pick(($event.target as HTMLInputElement).files?.[0])">
          </template>
        </div>
        <div v-if="installing.error" class="mt-3 rounded-btn border border-error/40 bg-error/5 px-3 py-2 text-[13px]" role="alert" data-testid="connection-package-problems">
          <div class="flex items-center gap-2 font-semibold"><X :size="14" class="text-error-text" aria-hidden="true" />{{ installing.file?.name }}: {{ installing.error }}</div>
          <ul v-if="installing.problems.length" class="m-0 mt-1 pl-5 text-muted"><li v-for="p in installing.problems" :key="p">{{ p }}</li></ul>
        </div>
        <p class="note-line"><Info :size="14" class="shrink-0" aria-hidden="true" /><span>CoWork reads what the package declares before anything is installed, and checks every field.</span></p>
      </template>
      <template v-else>
        <div class="fileline" data-testid="connection-package-file-line">
          <span class="icon"><CanvasKindIcon :icon="installing.checked.package.icon" :fallback="Puzzle" :size="15" /></span>
          <b>{{ installing.checked.package.title }} {{ installing.checked.package.version }}</b>
          <span class="text-muted">{{ installing.checked.package.publisher ? `by ${installing.checked.package.publisher} · ` : '' }}{{ installing.file?.name }} · {{ size(installing.checked.size) }}</span>
          <span class="pill ok"><Check :size="12" aria-hidden="true" />connection.json is valid</span>
        </div>
        <div class="parsed" data-testid="connection-package-declares">
          <template v-for="row in packageRows(installing.checked.package)" :key="row.k"><div class="k">{{ row.k }}</div><div>{{ row.v }}</div></template>
        </div>
        <details class="raw"><summary>connection.json</summary><pre data-testid="connection-package-manifest">{{ installing.checked.manifest }}</pre></details>
        <ErrorNote v-if="installing.error" :message="installing.error" class="mt-3" />
      </template>
      <div class="mt-4 flex justify-end gap-2">
        <Button v-if="installing.checked" variant="outline" class="mr-auto" @click="installing = { file: null, checked: null, problems: [], error: '', busy: false }"><ChevronLeft :size="14" />Another file</Button>
        <Button variant="outline" @click="installing = null">Cancel</Button>
        <Button v-if="installing.checked" data-testid="do-install-connection-package" :disabled="installing.busy" @click="install">{{ installing.busy ? 'Installing…' : `Install ${installing.checked.package.title}` }}</Button>
      </div>
    </template>
  </div>
</template>
<style scoped>
.icon { display: grid; place-items: center; width: 30px; height: 30px; border: 1px solid var(--border); border-radius: var(--radius-btn); color: var(--muted); flex-shrink: 0; }
.conns { list-style: none; margin: 0; padding: 0; }
.conns li { display: flex; align-items: flex-start; gap: 12px; padding: 10px 0; border-bottom: 1px solid var(--border); }
.conns li.fresh { animation: fresh 1.6s ease-out; }
@keyframes fresh { from { background: color-mix(in srgb, var(--accent) 12%, transparent); } to { background: transparent; } }
@media (prefers-reduced-motion: reduce) { .conns li.fresh { animation: none; } }
.l2 { font-size: 12.5px; color: var(--muted); margin-top: 2px; }
.pill { display: inline-flex; align-items: center; gap: 4px; padding: 0 8px; border-radius: 999px; font-size: 11.5px; font-weight: 500; line-height: 20px; white-space: nowrap; color: var(--muted); background: color-mix(in srgb, var(--text) 7%, transparent); }
.pill.ok { color: var(--running-text); background: color-mix(in srgb, var(--running) 12%, transparent); }
.codebox { margin: 0 0 12px; padding: 10px 12px; border: 1px solid var(--border); border-radius: var(--radius-card); background: var(--card-bg); }
.codebox .code { font: 600 16px/1 var(--font-mono-stack); letter-spacing: .08em; padding: 7px 10px; border: 1px solid var(--border); border-radius: var(--radius-btn); background: var(--main-bg); }
.okline { display: flex; align-items: flex-start; gap: 8px; font-size: 13px; margin: 0 0 10px; padding: 8px 10px; border-radius: 8px; background: color-mix(in srgb, var(--running) 9%, transparent); }
.okline b { font-weight: 600; }
.okline span span { color: var(--muted); }
.note-line { font-size: 12.5px; color: var(--muted); display: flex; gap: 8px; align-items: flex-start; margin: 12px 0 0; }
.note-line svg { margin-top: 2px; }
.drop { border: 1.5px dashed var(--border-strong); border-radius: var(--radius-card); padding: 28px 16px; text-align: center; display: grid; justify-items: center; gap: 8px; }
.drop.over { border-color: var(--accent); background: color-mix(in srgb, var(--accent) 6%, transparent); }
.drop b { font-size: 14px; font-weight: 600; }
.fileline { display: flex; align-items: center; gap: 8px; font-size: 13px; margin-bottom: 10px; flex-wrap: wrap; }
.parsed { display: grid; grid-template-columns: 150px minmax(0, 1fr); border: 1px solid var(--border); border-radius: var(--radius-card); overflow: hidden; font-size: 13px; }
.parsed > div { padding: 8px 12px; border-bottom: 1px solid var(--border); min-width: 0; overflow-wrap: anywhere; }
.parsed > div:nth-last-child(-n+2) { border-bottom: 0; }
.parsed .k { color: var(--muted); font-size: 12.5px; }
@media (max-width: 520px) { .parsed { grid-template-columns: minmax(0, 1fr); } .parsed > div.k { border-bottom: 0; padding-bottom: 0; } }
.raw { margin-top: 10px; }
.raw summary { cursor: pointer; font-size: 12.5px; color: var(--accent-text); }
.raw pre { margin: 8px 0 0; padding: 10px 12px; background: var(--main-bg); border: 1px solid var(--border); border-radius: var(--radius-btn); font: 11.5px/1.6 var(--font-mono-stack); overflow-x: auto; max-height: 260px; }
</style>
