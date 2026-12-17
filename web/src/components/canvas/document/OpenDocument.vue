<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { FileText, FileCode, Upload, GitBranch, CircleDot, Presentation } from 'lucide-vue-next'
import { get, post } from '@/api'
import { artifactById, loadArtifact, openInCanvas, threadCanvases } from '@/artifacts'
import { store } from '@/store'
import { Button } from '@/components/ui/button'
import AppDialog from '../../AppDialog.vue'
import { languageOfFile } from './code'

// "Open a document in this thread" (writing together, slice 1): a new one in CoWork (rich text that reads and writes Markdown, or code by its
// file name), one from a markdown or code artifact the thread shows (naming a version saves the artifact's next one), or a file from this
// computer; or a new whiteboard by its name (the Whiteboard kind). Everyone who sees the thread can open it, see who's in it and follow them; agents in the thread can read it.
const props = defineProps<{ threadId: number }>()
const emit = defineEmits<{ close: [] }>()

type Pick = { kind: 'new' } | { kind: 'whiteboard' } | { kind: 'artifact'; id: number } | { kind: 'upload' } | { kind: 'repository' } | { kind: 'outside'; service: string; doc: string }
const pick = ref<Pick>({ kind: 'new' })
const title = ref(''), boardName = ref(''), format = ref<'rich' | 'code'>('rich'), fileName = ref('')
const upload = ref<{ name: string; text: string } | null>(null)
const error = ref(''), busy = ref(false)
const MAX_UPLOAD = 256 * 1024

const replies = computed(() => store.feed.thread?.rootId === props.threadId ? store.feed.thread.replies : [])
const candidates = computed(() => threadCanvases(replies.value).filter(c => c.kind === 'artifact').map(c => artifactById(c.id))
  .filter((a): a is NonNullable<typeof a> => !!a && (a.kind === 'markdown' || (a.kind === 'file' || a.kind === 'json') && languageOfFile(a.path) != null)))
onMounted(() => { for (const c of threadCanvases(replies.value)) if (c.kind === 'artifact') void loadArtifact(c.id) })
// the project's repositories (its standing access): a file on a branch of one of them
const repositories = ref<{ host: string; repository: string }[]>([])
const repo = ref(''), branch = ref(''), path = ref('')
onMounted(async () => { try { repositories.value = await get(`/threads/${props.threadId}/repositories`); repo.value = repositories.value[0]?.repository ?? '' } catch { /* none */ } })
// the connected services whose documents open by an id: an issue (saved back), a page (read only here)
interface DocumentService { service: string; name: string; kinds: { kind: string; noun: string; example: string | null; writes: boolean }[] }
const services = ref<DocumentService[]>([])
const outsideId = ref('')
onMounted(async () => { try { services.value = await get(`/threads/${props.threadId}/document-services`) } catch { /* none */ } })

async function chosen(e: Event) {
  const f = (e.target as HTMLInputElement).files?.[0]
  error.value = ''
  if (!f) return
  if (f.size > MAX_UPLOAD) { error.value = `${f.name} is ${Math.round(f.size / 1024)} KB; a document holds at most 256 KB of text.`; return }
  upload.value = { name: f.name, text: await f.text() }
}

const ready = computed(() => pick.value.kind === 'whiteboard' ? !!boardName.value.trim() : pick.value.kind === 'outside' ? !!outsideId.value.trim() : pick.value.kind === 'repository' ? !!repo.value && !!path.value.trim() : pick.value.kind === 'new' ? (format.value === 'rich' ? !!title.value.trim() : !!fileName.value.trim()) : pick.value.kind === 'upload' ? !!upload.value : true)

async function open() {
  if (!ready.value || busy.value) return
  busy.value = true; error.value = ''
  const p = pick.value
  if (p.kind === 'whiteboard') {
    try {
      const r = await post<{ canvasId: number }>(`/threads/${props.threadId}/whiteboards`, { name: boardName.value.trim() })
      openInCanvas(props.threadId, r.canvasId, null, 'whiteboard')
      emit('close')
    } catch (e) { error.value = e instanceof Error ? e.message : 'Couldn\'t open it. Try again.' }
    finally { busy.value = false }
    return
  }
  // a new rich document starts with its title as its heading, so it's never empty (two browsers opening an empty one would each add a line)
  const body = p.kind === 'outside' ? { input: { source: { kind: p.doc, service: p.service, id: outsideId.value.trim() } } }
    : p.kind === 'repository' ? { input: { source: { kind: 'repository', repository: repo.value, branch: branch.value.trim() || undefined, path: path.value.trim().replace(/^\//, '') } } }
    : p.kind === 'artifact' ? { input: { source: { kind: 'artifact', artifact: p.id } } }
    : p.kind === 'upload' ? { title: upload.value!.name, input: { source: { kind: 'cowork' }, ...formatOf(upload.value!.name), text: upload.value!.text } }
    : format.value === 'rich' ? { title: title.value.trim(), input: { source: { kind: 'cowork' }, format: 'markdown', text: `# ${title.value.trim()}\n\n` } }
    : { title: fileName.value.trim(), input: { source: { kind: 'cowork' }, format: 'code', language: languageOfFile(fileName.value.trim()) } }
  try {
    const r = await post<{ canvasId: number }>(`/threads/${props.threadId}/documents`, body)
    openInCanvas(props.threadId, r.canvasId, null, 'document')
    emit('close')
  } catch (e) { error.value = e instanceof Error ? e.message : 'Couldn\'t open it. Try again.' }
  finally { busy.value = false }
}
const formatOf = (name: string) => /\.(md|markdown|txt)$/i.test(name) || !languageOfFile(name) ? { format: 'markdown' } : { format: 'code', language: languageOfFile(name) }
const isPick = (p: Pick) => JSON.stringify(p) === JSON.stringify(pick.value)
</script>
<template>
  <AppDialog title="Open a document or a whiteboard in this thread" description="Everyone who sees the thread can open it, see who's in it, and follow them. Agents in the thread can read it." wide @close="emit('close')">
    <div class="grid gap-3" data-testid="open-document">
      <div class="grid gap-1.5">
        <div class="text-[12px] text-muted">New</div>
        <button type="button" class="opt" :class="isPick({ kind: 'new' }) && 'on'" data-testid="open-document-new" @click="pick = { kind: 'new' }">
          <FileText :size="16" class="text-muted" /><span><b>New document</b><small>Markdown, or code</small></span></button>
        <div v-if="pick.kind === 'new'" class="ml-9 grid gap-2">
          <div class="flex gap-1.5" role="radiogroup" aria-label="What it is">
            <Button size="sm" class="h-7 text-[12.5px]" :variant="format === 'rich' ? 'default' : 'outline'" role="radio" :aria-checked="format === 'rich'" data-testid="open-document-rich" @click="format = 'rich'">Rich text (Markdown)</Button>
            <Button size="sm" class="h-7 text-[12.5px]" :variant="format === 'code' ? 'default' : 'outline'" role="radio" :aria-checked="format === 'code'" data-testid="open-document-code" @click="format = 'code'">Code</Button>
          </div>
          <input v-if="format === 'rich'" v-model="title" class="field" placeholder="Split payments spec" aria-label="Its title" data-testid="open-document-title" @keydown.enter="open" />
          <input v-else v-model="fileName" class="field font-mono" placeholder="split.ts" aria-label="Its file name (the language comes from it)" data-testid="open-document-file" @keydown.enter="open" />
        </div>
        <button type="button" class="opt" :class="isPick({ kind: 'whiteboard' }) && 'on'" data-testid="open-whiteboard" @click="pick = { kind: 'whiteboard' }">
          <Presentation :size="16" class="text-muted" /><span><b>New whiteboard</b><small>Stickies, shapes, arrows and drawing, together</small></span></button>
        <div v-if="pick.kind === 'whiteboard'" class="ml-9 grid gap-2">
          <input v-model="boardName" class="field" placeholder="Retry flow" aria-label="Its name" data-testid="open-whiteboard-name" @keydown.enter="open" />
        </div>
      </div>
      <div v-if="candidates.length" class="grid gap-1.5">
        <div class="text-[12px] text-muted">From this thread</div>
        <button v-for="a in candidates" :key="a.id" type="button" class="opt" :class="isPick({ kind: 'artifact', id: a.id }) && 'on'" data-testid="open-document-artifact" :data-artifact="a.id" @click="pick = { kind: 'artifact', id: a.id }">
          <FileCode :size="16" class="text-muted" /><span><b>{{ a.path.split('/').pop() }}, version {{ a.version }}</b><small>{{ a.title }} · naming a version saves version {{ a.version + 1 }}</small></span></button>
      </div>
      <div v-if="repositories.length" class="grid gap-1.5">
        <div class="text-[12px] text-muted">From a repository</div>
        <button type="button" class="opt" :class="pick.kind === 'repository' && 'on'" data-testid="open-document-repository" @click="pick = { kind: 'repository' }">
          <GitBranch :size="16" class="text-muted" /><span><b>A file in a repository</b><small>{{ repositories.map(r => r.repository.split('/').pop()).join(', ') }} · commit it back to its branch from the document</small></span></button>
        <div v-if="pick.kind === 'repository'" class="ml-9 grid gap-2">
          <select v-model="repo" class="field" aria-label="Repository" data-testid="open-document-repo"><option v-for="r in repositories" :key="r.repository" :value="r.repository">{{ r.repository }}</option></select>
          <input v-model="branch" class="field font-mono" placeholder="Branch (its default if empty), e.g. rosa/split-payments" aria-label="Branch" data-testid="open-document-branch" />
          <input v-model="path" class="field font-mono" placeholder="Path, e.g. src/checkout/split.ts" aria-label="Path" data-testid="open-document-path" @keydown.enter="open" />
        </div>
      </div>
      <div v-if="services.length" class="grid gap-1.5">
        <div class="text-[12px] text-muted">From a connection</div>
        <template v-for="sv in services" :key="sv.service">
          <template v-for="k in sv.kinds" :key="k.kind">
            <button type="button" class="opt" :class="pick.kind === 'outside' && pick.service === sv.service && pick.doc === k.kind && 'on'" data-testid="open-document-outside" :data-service="sv.service" :data-kind="k.kind"
              @click="pick = { kind: 'outside', service: sv.service, doc: k.kind }; outsideId = ''">
              <CircleDot :size="16" class="text-muted" /><span><b>{{ k.noun === 'issue' ? `A ${sv.name} issue` : `A ${sv.name} ${k.noun}` }}</b>
                <small>{{ k.example ? `e.g. ${k.example} · ` : '' }}{{ k.writes ? `save its description back to ${sv.name}; its fields stay there` : 'read only here' }}</small></span></button>
            <div v-if="pick.kind === 'outside' && pick.service === sv.service && pick.doc === k.kind" class="ml-9 grid gap-2">
              <input v-model="outsideId" class="field font-mono" :placeholder="k.example ?? 'Its id'" :aria-label="`The ${k.noun}'s id`" data-testid="open-document-outside-id" @keydown.enter="open" />
            </div>
          </template>
        </template>
      </div>
      <div class="grid gap-1.5">
        <div class="text-[12px] text-muted">Upload</div>
        <label class="opt cursor-pointer" :class="pick.kind === 'upload' && 'on'" data-testid="open-document-upload" @click="pick = { kind: 'upload' }">
          <Upload :size="16" class="text-muted" /><span><b>{{ upload ? upload.name : 'A file from your computer' }}</b><small>.md, .txt or code, up to 256 KB</small></span>
          <input type="file" class="sr-only" accept=".md,.markdown,.txt,.ts,.tsx,.js,.jsx,.mjs,.py,.json,.css,.html,.vue" @change="chosen" />
        </label>
      </div>
      <p v-if="error" class="text-[12.5px] text-error-text" data-testid="open-document-error">{{ error }}</p>
    </div>
    <template #footer>
      <Button variant="ghost" @click="emit('close')">Cancel</Button>
      <Button :disabled="!ready || busy" data-testid="open-document-open" @click="open">Open</Button>
    </template>
  </AppDialog>
</template>
<style scoped>
.opt { display: flex; align-items: center; gap: 12px; width: 100%; padding: 9px 12px; border: 1px solid var(--border); border-radius: var(--radius-card); background: var(--card-bg); color: var(--text); text-align: left; cursor: pointer; }
.opt:hover { border-color: var(--border-strong); }
.opt.on { border-color: color-mix(in srgb, var(--accent) 70%, transparent); box-shadow: 0 0 0 1px color-mix(in srgb, var(--accent) 40%, transparent); }
.opt b { display: block; font-size: 13.5px; font-weight: 600; }
.opt small { display: block; font-size: 12px; color: var(--muted); }
.field { height: 34px; border-radius: var(--radius-btn); border: 1px solid var(--border); background: var(--main-bg); padding: 0 10px; font-size: 13px; color: var(--text); outline: none; }
.field:focus { border-color: color-mix(in srgb, var(--accent) 60%, transparent); }
</style>
