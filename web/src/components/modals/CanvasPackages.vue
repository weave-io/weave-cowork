<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { Check, ChevronLeft, FileArchive, Info, MoreHorizontal, Plus, ShieldCheck, Trash2, Upload, X } from 'lucide-vue-next'
import { get, del, upload, ApiError } from '../../api'
import { confirmAction } from '@/components/ui/confirm'
import { store, closeModal } from '../../store'
import AppDialog from '../AppDialog.vue'
import CanvasKindIcon from '../canvas/CanvasKindIcon.vue'
import { Button } from '@/components/ui/button'
import { ErrorNote } from '@/components/ui/error-note'
import { Spinner } from '@/components/ui/spinner'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'

// Canvas packages (mockups/cowork/canvas-kinds.html, step 1): an admin's list of the kinds of canvas agents can open beside a thread, on top of
// what CoWork draws itself. Plan and Diagram ship with CoWork; an admin installs others from a .zip, after seeing what its canvas.json declares
// (Install canvas package), and removes them (Remove canvas package). A lead turns each on per project, in project settings.
interface Pkg {
  id: string; version: string; title: string; publisher: string | null; summary: string | null; icon: string | null
  kinds: string[]; reads: string[]; shipsWithCoWork: boolean; enabledIn: number; installedBy: string | null; installedAt: number | null
}
interface Declares {
  id: string; version: string; title: string; publisher: string | null; description: string; summary: string | null; icon: string | null
  kinds: { id: string; drawn: string }[]; reads: string[]; actions: { name: string; asks: boolean }[]; files: number; size: number; manifest: string
}
const list = ref<Pkg[] | null>(null), error = ref('')
const installing = ref<null | { file: File | null; declares: Declares | null; problems: string[]; error: string; busy: boolean }>(null)
const justInstalled = ref<string | null>(null), dragging = ref(false)
const input = ref<HTMLInputElement | null>(null)

async function load() { try { list.value = await get('/canvas-packages') } catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' } }
onMounted(load)
watch(() => store.canvasKindsVersion, load)

const reads = (r: string[]) => r.length ? r.join(', ') : 'nothing'
const projects = (n: number) => n === 0 ? 'no projects yet' : n === 1 ? '1 project' : `${n} projects`
const size = (b: number) => b < 1024 ? `${b} B` : `${Math.max(1, Math.round(b / 1024))} KB`
const day = (ms: number) => new Date(ms).toLocaleDateString(undefined, { day: 'numeric', month: 'short' })
const fresh = computed(() => list.value?.find(p => p.id === justInstalled.value) ?? null)

function startInstall() { justInstalled.value = null; installing.value = { file: null, declares: null, problems: [], error: '', busy: false } }
/** what CoWork reads from the package, checked as installing would; nothing is installed yet */
async function pick(file: File | null | undefined) {
  if (!file || !installing.value) return
  installing.value = { file, declares: null, problems: [], error: '', busy: true }
  try { installing.value.declares = await upload<Declares>('/canvas-packages/check', file, file.name) }
  catch (e) { installing.value.error = e instanceof ApiError ? e.message : 'Try again.'; installing.value.problems = e instanceof ApiError ? e.problems : [] }
  finally { installing.value.busy = false }
}
function dropped(e: DragEvent) { dragging.value = false; void pick(e.dataTransfer?.files?.[0]) }
async function install() {
  const i = installing.value; if (!i?.file || !i.declares) return
  i.busy = true; i.error = ''
  try { await upload('/canvas-packages', i.file, i.file.name); justInstalled.value = i.declares.id; installing.value = null; await load() }
  catch (e) { i.error = e instanceof ApiError ? e.message : 'Try again.'; i.problems = e instanceof ApiError ? e.problems : [] }
  finally { i.busy = false }
}
async function remove(p: Pkg) {
  await confirmAction({
    title: `Remove ${p.title}?`, destructive: true, confirmLabel: `Remove ${p.title}`, busyLabel: 'Removing…', errorMessage: `Couldn't remove ${p.title}.`,
    body: `Its kinds leave every project${p.enabledIn ? ` (${p.enabledIn === 1 ? '1 project has' : `${p.enabledIn} projects have`} it on)` : ''}. Canvases already open in threads keep their last state, read-only.`,
    run: async () => { await del(`/canvas-packages/${p.id}`); if (justInstalled.value === p.id) justInstalled.value = null; await load() },
  })
}
</script>
<template>
  <AppDialog v-if="!installing" title="Canvas packages" description="Kinds of canvas agents can open beside a thread, on top of what CoWork shows itself. A lead turns them on per project." wide @close="closeModal">
    <Spinner v-if="!list && !error" />
    <template v-if="list">
      <p v-if="fresh" class="okline" data-testid="package-installed"><Check :size="15" class="text-running-text" aria-hidden="true" />{{ fresh.title }} is installed. <span>A lead turns it on per project.</span></p>
      <div class="mb-1 flex items-center gap-2">
        <h3 class="m-0 text-[11px] font-semibold tracking-[0.05em] text-muted uppercase">Installed — {{ list.length }}</h3>
        <Button size="sm" variant="outline" class="ml-auto" data-testid="install-package" @click="startInstall"><Plus :size="14" />Install a package</Button>
      </div>
      <ul class="m-0 list-none p-0" data-testid="canvas-packages">
        <li v-for="p in list" :key="p.id" class="pkg" :class="p.id === justInstalled && 'fresh'" :data-package="p.id">
          <span class="icon"><CanvasKindIcon :icon="p.icon" /></span>
          <div class="min-w-0 flex-1">
            <div class="flex flex-wrap items-center gap-x-2 gap-y-1 text-[13.5px]">
              <b class="font-semibold">{{ p.title }}</b><span class="font-mono text-[12px] text-muted">{{ p.version }}</span>
              <span v-if="p.shipsWithCoWork" class="pill">Built in</span><span v-else class="pill acc">Custom</span>
            </div>
            <div class="l2">Declares <template v-for="(k, i) in p.kinds" :key="k"><span v-if="i">, </span><span class="font-mono text-[11.5px] text-text">{{ k }}</span></template>
              · reads: {{ reads(p.reads) }} · enabled in {{ projects(p.enabledIn) }}</div>
            <div class="l2" data-testid="package-from">{{ p.shipsWithCoWork ? 'Ships with CoWork' : `${p.publisher ? `${p.publisher} · ` : ''}installed by ${p.installedBy ?? 'an admin'}${p.installedAt ? ` on ${day(p.installedAt)}` : ''}` }}</div>
          </div>
          <DropdownMenu>
            <DropdownMenuTrigger as-child>
              <Button variant="toolbar-icon" size="toolbar" :aria-label="`More for ${p.title}`" :data-testid="`package-menu-${p.id}`"><MoreHorizontal :size="16" /></Button>
            </DropdownMenuTrigger>
            <DropdownMenuContent align="end" class="w-64">
              <DropdownMenuItem v-if="p.shipsWithCoWork" disabled><Trash2 />Remove</DropdownMenuItem>
              <p v-if="p.shipsWithCoWork" class="m-0 px-2 pt-0.5 pb-1.5 text-[12px] text-muted">Ships with CoWork, so it stays. A lead turns it off per project.</p>
              <DropdownMenuItem v-else variant="destructive" :data-testid="`remove-package-${p.id}`" @select="remove(p)"><Trash2 />Remove {{ p.title }}…</DropdownMenuItem>
            </DropdownMenuContent>
          </DropdownMenu>
        </li>
      </ul>
      <p class="note-line"><ShieldCheck :size="14" class="shrink-0" aria-hidden="true" /><span>A package's view runs sandboxed on the artifact origin and can't reach the network. It sees only its own canvas, and from the thread only what it says it reads.</span></p>
    </template>
    <ErrorNote v-if="error" :message="error" class="mt-3" />
  </AppDialog>

  <AppDialog v-else title="Install a package" :description="installing.declares ? 'This is what the package declares. Check it before you install it.' : 'A .zip with a canvas.json at its root.'" wide @close="installing = null">
    <template v-if="!installing.declares">
      <div class="drop" :class="dragging && 'over'" data-testid="package-drop" @dragover.prevent="dragging = true" @dragleave="dragging = false" @drop.prevent="dropped">
        <Spinner v-if="installing.busy" />
        <template v-else>
          <Upload :size="22" class="text-muted" aria-hidden="true" />
          <b>Drop a package's .zip here</b><span class="text-[13px] text-muted">or</span>
          <Button variant="outline" data-testid="choose-zip" @click="input?.click()"><FileArchive :size="14" />Choose a .zip…</Button>
          <input ref="input" type="file" accept=".zip,application/zip" class="hidden" data-testid="package-file" @change="pick(($event.target as HTMLInputElement).files?.[0])">
        </template>
      </div>
      <div v-if="installing.error" class="mt-3 rounded-btn border border-error/40 bg-error/5 px-3 py-2 text-[13px]" role="alert" data-testid="package-problems">
        <div class="flex items-center gap-2 font-semibold"><X :size="14" class="text-error-text" aria-hidden="true" />{{ installing.file?.name }}: {{ installing.error }}</div>
        <ul v-if="installing.problems.length" class="m-0 mt-1 pl-5 text-muted"><li v-for="p in installing.problems" :key="p">{{ p }}</li></ul>
      </div>
      <p class="note-line"><Info :size="14" class="shrink-0" aria-hidden="true" /><span>A package is a folder with a <span class="font-mono">canvas.json</span>, its view and its files. CoWork reads what it declares before anything is installed. Its view runs sandboxed and can't reach the network.</span></p>
    </template>
    <template v-else>
      <div class="mb-2.5 flex flex-wrap items-center gap-2 text-[13px]" data-testid="package-file-line"><Check :size="15" class="text-running-text" aria-hidden="true" />
        <span class="font-mono">{{ installing.file?.name }}</span><span class="text-muted">· {{ size(installing.declares.size) }} · {{ installing.declares.files }} files · canvas.json is valid</span></div>
      <div class="parsed" data-testid="package-declares">
        <div class="k">Id</div><div class="font-mono">{{ installing.declares.id }}</div>
        <div class="k">Version</div><div class="font-mono">{{ installing.declares.version }}</div>
        <div class="k">Title</div><div class="flex items-center gap-2"><CanvasKindIcon :icon="installing.declares.icon" :size="14" />{{ installing.declares.title }}<span v-if="installing.declares.publisher" class="text-muted">· from {{ installing.declares.publisher }}</span></div>
        <div class="k">Description, for agents</div><div>{{ installing.declares.description }}</div>
        <div class="k">Kinds</div><div class="flex flex-wrap items-center gap-1.5"><template v-for="k in installing.declares.kinds" :key="k.id"><span class="font-mono">{{ k.id }}</span><span class="pill">{{ k.drawn }}</span></template></div>
        <div class="k">Reads</div><div>{{ installing.declares.reads.length ? installing.declares.reads.join(', ') + ', from the thread' : 'nothing from the thread' }}</div>
      </div>
      <p class="note-line"><ShieldCheck :size="14" class="shrink-0" aria-hidden="true" /><span>Its view runs sandboxed on the artifact origin and can't reach the network. It changes only its own canvas's state, checked against its schema.</span></p>
      <details class="raw"><summary>Show canvas.json</summary><pre data-testid="package-manifest">{{ installing.declares.manifest }}</pre></details>
      <ErrorNote v-if="installing.error" :message="installing.error" class="mt-3" />
    </template>
    <template #footer>
      <Button v-if="installing.declares" variant="outline" class="mr-auto" @click="installing = { file: null, declares: null, problems: [], error: '', busy: false }"><ChevronLeft :size="14" />Another file</Button>
      <Button variant="outline" @click="installing = null">Cancel</Button>
      <Button v-if="installing.declares" data-testid="do-install" :disabled="installing.busy" @click="install">{{ installing.busy ? 'Installing…' : 'Install' }}</Button>
    </template>
  </AppDialog>
</template>
<style scoped>
.pkg { display: flex; align-items: flex-start; gap: 12px; padding: 10px 0; border-bottom: 1px solid var(--border); }
.pkg.fresh { animation: fresh 1.6s ease-out; }
@keyframes fresh { from { background: color-mix(in srgb, var(--accent) 12%, transparent); } to { background: transparent; } }
@media (prefers-reduced-motion: reduce) { .pkg.fresh { animation: none; } }
.icon { display: grid; place-items: center; width: 32px; height: 32px; border: 1px solid var(--border); border-radius: var(--radius-btn); color: var(--muted); flex-shrink: 0; }
.l2 { font-size: 12.5px; color: var(--muted); margin-top: 2px; }
.pill { display: inline-flex; align-items: center; padding: 0 8px; border-radius: 999px; font-size: 11.5px; font-weight: 500; line-height: 20px; white-space: nowrap; color: var(--muted); background: color-mix(in srgb, var(--text) 7%, transparent); }
.pill.acc { color: var(--accent-text); background: var(--accent-dim); }
.note-line { font-size: 12.5px; color: var(--muted); display: flex; gap: 8px; align-items: flex-start; margin: 12px 0 0; }
.note-line svg { margin-top: 2px; }
.okline { display: flex; align-items: center; gap: 8px; font-size: 13px; font-weight: 600; margin: 0 0 10px; padding: 8px 10px; border-radius: var(--radius-btn); background: color-mix(in srgb, var(--running) 9%, transparent); }
.okline span { font-weight: 400; color: var(--muted); }
.drop { border: 1.5px dashed var(--border-strong); border-radius: var(--radius-card); padding: 28px 16px; text-align: center; display: grid; justify-items: center; gap: 8px; }
.drop.over { border-color: var(--accent); background: color-mix(in srgb, var(--accent) 6%, transparent); }
.drop b { font-size: 14px; font-weight: 600; }
.parsed { display: grid; grid-template-columns: 150px minmax(0, 1fr); border: 1px solid var(--border); border-radius: var(--radius-card); overflow: hidden; font-size: 13px; }
.parsed > div { padding: 8px 12px; border-bottom: 1px solid var(--border); min-width: 0; overflow-wrap: anywhere; }
.parsed > div:nth-last-child(-n+2) { border-bottom: 0; }
.parsed .k { color: var(--muted); font-size: 12.5px; }
@media (max-width: 520px) { .parsed { grid-template-columns: 1fr; } .parsed .k { border-bottom: 0; padding-bottom: 0; } }
.raw { margin-top: 10px; }
.raw summary { cursor: pointer; font-size: 12.5px; color: var(--accent-text); }
.raw pre { margin: 8px 0 0; padding: 10px 12px; background: var(--main-bg); border: 1px solid var(--border); border-radius: var(--radius-btn); font: 11.5px/1.6 var(--font-mono-stack); overflow-x: auto; max-height: 260px; }
</style>
