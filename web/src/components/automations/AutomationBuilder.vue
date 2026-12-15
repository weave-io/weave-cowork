<script setup lang="ts">
import { computed, onMounted, reactive, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { Check, ChevronRight, CircleCheck, CircleHelp, ClipboardList, Clock, Copy, Hash, History, Hourglass, Lock, Menu, MessagesSquare, MinusCircle, Plus, ShieldCheck, Smile, UserPlus, Webhook, X, Zap, TriangleAlert } from 'lucide-vue-next'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import { get, post, put, ApiError } from '../../api'
import { store, memberById } from '../../store'
import { isPhone, navOpen } from '../../layout'
import { personVariables, projectWide, variables, type AutomationBody, type TriggerKind, type AutomationView, type Delivery, type Replay } from '../../automations'
import { Button } from '@/components/ui/button'
import { formatTime } from '@/lib/format'
import { Input } from '@/components/ui/input'
import { Textarea } from '@/components/ui/textarea'
import { Switch } from '@/components/ui/switch'
import { Spinner } from '@/components/ui/spinner'
import { ErrorNote } from '@/components/ui/error-note'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'

// The builder: when → if → then, without code (the prototype's step 7). When: a post in a channel of the project, by anyone, a person or a
// service. If: its text contains some words, and it isn't a reply. Then: give the work to an agent, with an instruction that names the post and
// never pastes it. Beside it: who answers its agents' asks. Leads change it; everyone else in the project reads it.
const props = defineProps<{ projectId: number; automationId: number | null }>()
const router = useRouter()
const project = computed(() => store.projects.find(p => p.id === props.projectId) ?? null)
const canManage = ref(false), leads = ref<string[]>([]), loaded = ref(false), error = ref(''), saving = ref(false)
const saved = ref<AutomationView | null>(null)
const details = ref<{ people: { id: number; role: 'lead' | 'member' }[]; agents: { id: number; handle: string; displayName: string }[] } | null>(null)
const on = ref(true)

const channels = computed(() => store.channels.filter(c => c.projectId === props.projectId && c.kind === 'text'))
const form = reactive<AutomationBody>({
  name: '',
  trigger: { kind: 'post', channelId: null, author: { kind: 'anyone', id: null }, contains: null, notAReply: true, groupBy: null, windowMinutes: 30, days: [5], at: '16:00', timeZone: null, where: [], groupField: null, emoji: '', waitMinutes: 60, resolvedBy: null,
    form: { title: '', questions: [{ label: 'What happened', long: true, required: true }] } },
  runsAnHour: 10,
  steps: [{ kind: 'giveWork', agentId: null, instruction: '' }],
  whoAnswers: { kind: 'person', personId: store.meId },
})

onMounted(async () => {
  try {
    details.value = await get(`/projects/${props.projectId}`)
    if (props.automationId != null) {
      const r = await get(`/projects/${props.projectId}/automations/${props.automationId}`)
      canManage.value = r.canManage; leads.value = r.leads; saved.value = r.automation
      fill(r.automation)
      const kept = sessionStorage.getItem(`cowork:secrets:${props.automationId}`)
      if (kept) { shownSecrets.value = JSON.parse(kept); sessionStorage.removeItem(`cowork:secrets:${props.automationId}`) }
    } else {
      const r = await get(`/projects/${props.projectId}/automations`)
      canManage.value = r.canManage; leads.value = r.leads
      form.trigger.channelId = channels.value[0]?.id ?? null
    }
  } catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' }
  loaded.value = true
})

function fill(a: AutomationView) {
  form.name = a.name
  form.trigger = { kind: a.trigger.kind, channelId: a.trigger.channelId, author: { kind: a.trigger.author.kind, id: a.trigger.author.id }, contains: a.trigger.contains, notAReply: a.trigger.notAReply,
    groupBy: a.trigger.groupBy, windowMinutes: a.trigger.windowMinutes, days: a.trigger.days ?? [5], at: a.trigger.at ?? '16:00', timeZone: a.trigger.timeZone ?? null,
    where: (a.trigger.where ?? []).map(w => ({ ...w })), groupField: a.trigger.groupField ?? null, emoji: a.trigger.emoji ?? '', waitMinutes: a.trigger.waitMinutes ?? 60, resolvedBy: a.trigger.resolvedBy ?? null,
    form: a.trigger.form ? { title: a.trigger.form.title, questions: a.trigger.form.questions.map(q => ({ ...q })) } : { title: '', questions: [{ label: 'What happened', long: true, required: true }] } }
  form.runsAnHour = a.runsAnHour
  form.steps = a.steps.map(s => ({ kind: s.kind, agentId: s.agentId ?? null, instruction: s.instruction ?? '', question: s.question ?? '', yes: s.yes ?? '', no: s.no ?? '',
    channelId: s.channelId ?? null, text: s.text ?? null, answerOf: s.answerOf ?? null, url: s.url ?? '', whenResolved: s.whenResolved ?? false }))
  if (a.trigger.kind === 'webhook') loadDeliveries()
  form.whoAnswers = { kind: a.whoAnswers.kind, personId: a.whoAnswers.personId }
  const w = a.trigger.waitMinutes ?? 60
  waitUnit.value = w % 1440 === 0 ? 'days' : w % 60 === 0 ? 'hours' : 'minutes'
  on.value = a.state === 'on'
}

const channel = computed(() => store.channels.find(c => c.id === form.trigger.channelId) ?? null)
const people = computed(() => (details.value?.people ?? []).map(p => memberById(p.id)).filter(m => m && !m.removed))
// agents a step can give work to: enabled in the project and able to see the watched channel (Give work doesn't check the channel); anywhere in
// the project, any of them (a run whose agent can't see where it happened fails, and says so)
const agents = computed(() => (details.value?.agents ?? []).filter(a => form.trigger.channelId === 0 || channel.value?.memberIds.includes(a.id)))
// what starts it: the prototype's "In CoWork" triggers, then a webhook. A reaction, a resolved thread and an ask that waits may watch the whole project.
const KINDS: { kind: TriggerKind; label: string; icon: unknown }[] = [
  { kind: 'post', label: 'A post in a channel', icon: Hash }, { kind: 'reaction', label: 'A reaction on a post', icon: Smile },
  { kind: 'resolved', label: 'A thread is resolved', icon: CircleCheck }, { kind: 'waiting', label: 'An ask waits longer than…', icon: Hourglass },
  { kind: 'joined', label: 'Someone joins the project', icon: UserPlus }, { kind: 'form', label: 'A form', icon: ClipboardList },
  { kind: 'schedule', label: 'A schedule', icon: Clock }, { kind: 'webhook', label: 'A webhook', icon: Webhook },
]
function pickKind(k: TriggerKind) {
  form.trigger.kind = k
  if (form.trigger.channelId === 0 && !projectWide(k)) form.trigger.channelId = channels.value[0]?.id ?? null
  if (form.whoAnswers.kind === 'caused' && !causes.value) form.whoAnswers.kind = 'person'
}
const channelValue = computed({ get: () => form.trigger.channelId != null ? String(form.trigger.channelId) : '', set: (v: string) => { form.trigger.channelId = Number(v) } })
// who caused it, for "Whoever caused it" (null: this trigger has nobody who causes it)
const causes = computed(() => ({ post: "The post's author", form: "The form's filler", reaction: 'Who reacted', resolved: 'Who resolved it', waiting: 'Whoever it waits for', joined: 'Who joined' } as Partial<Record<TriggerKind, string>>)[form.trigger.kind] ?? null)
// how long an ask waits, in minutes, hours or days
const waitUnit = ref<'minutes' | 'hours' | 'days'>('hours')
const UNIT = { minutes: 1, hours: 60, days: 1440 }
const waitN = computed({ get: () => form.trigger.waitMinutes / UNIT[waitUnit.value], set: (v: number) => { form.trigger.waitMinutes = Math.round(Number(v) * UNIT[waitUnit.value]) } })
function setUnit(u: string) { const n = waitN.value; waitUnit.value = u as 'minutes' | 'hours' | 'days'; waitN.value = n }
const services = computed(() => store.services.filter(s => !s.removed && form.trigger.channelId != null && s.channelIds.includes(form.trigger.channelId)))
const authorValue = computed({
  get: () => form.trigger.author.kind === 'anyone' ? 'anyone' : `${form.trigger.author.kind}:${form.trigger.author.id}`,
  set: (v: string) => { const [kind, id] = v.split(':'); form.trigger.author = { kind: kind as 'anyone' | 'person' | 'service', id: id ? Number(id) : null } },
})
const whoValue = computed({
  get: () => String(form.whoAnswers.personId ?? ''),
  set: (v: string) => { form.whoAnswers.personId = Number(v) },
})
const readOnly = computed(() => !canManage.value)
const groupValue = computed({ get: () => form.trigger.groupBy ?? 'none', set: (v: string) => { form.trigger.groupBy = v === 'none' ? null : v as 'commit' | 'author' } })

// a webhook: its address, its deliveries, the last one's fields (click one to use it in a step), and its secrets, shown once after a save
const hook = ref<{ address: string | null; deliveries: Delivery[]; sample: { path: string; value: string }[] | null } | null>(null)
const shownSecrets = ref<Record<string, string> | null>(null)
async function loadDeliveries() { if (props.automationId != null) try { hook.value = await get(`/projects/${props.projectId}/automations/${props.automationId}/deliveries`) } catch { /* none yet */ } }
watch(() => store.automationsVersion, () => { if (form.trigger.kind === 'webhook') loadDeliveries() })
async function newSecret() {
  error.value = ''
  try { shownSecrets.value = (await post(`/projects/${props.projectId}/automations/${props.automationId}/secret`)).secrets } catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' }
}
const lastField = ref<{ i: number; prop: 'instruction' | 'text' | 'url' } | null>(null)
function useField(path: string) {
  const at = lastField.value ?? (() => { const i = form.steps.map(s => s.kind).lastIndexOf('giveWork'); return i >= 0 ? { i, prop: 'instruction' as const } : null })()
  if (!at) return
  const s = form.steps[at.i] as Record<string, any>
  const t = (s[at.prop] ?? '') as string
  s[at.prop] = `${t}${t && !t.endsWith(' ') && !t.endsWith('/') ? ' ' : ''}{${path}}`
}
const hookGroup = computed({ get: () => form.trigger.groupField ?? '', set: (v: string) => { form.trigger.groupField = v.trim() || null; form.trigger.groupBy = v.trim() ? 'field' : null } })
function addStep(kind: 'giveWork' | 'approval' | 'post' | 'webhook') {
  if (kind === 'webhook') { form.steps.push({ kind, url: 'https://', whenResolved: false }); return }
  const lastGive = form.steps.map((s, i) => s.kind === 'giveWork' ? i + 1 : 0).filter(Boolean).pop() ?? null
  form.steps.push(kind === 'giveWork' ? { kind, agentId: null, instruction: '' }
    : kind === 'approval' ? { kind, question: '', yes: 'Approve', no: 'Decline' }
    : { kind, channelId: form.trigger.channelId, text: lastGive ? null : '', answerOf: lastGive })
}
// where a Post step may post: the project's channels and the public ones outside any project
const postChannels = computed(() => store.channels.filter(c => c.kind === 'text' && (c.projectId === props.projectId || (c.projectId == null && !c.isPrivate))))
const DAY = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat']
function toggleDay(d: number) { form.trigger.days = form.trigger.days.includes(d) ? form.trigger.days.filter(x => x !== d) : [...form.trigger.days, d].sort() }
const serverZone = Intl.DateTimeFormat().resolvedOptions().timeZone
const giveSteps = computed(() => form.steps.map((s, i) => ({ s, k: i + 1 })).filter(x => x.s.kind === 'giveWork'))
const agentOf = (k: number | null | undefined) => k ? agents.value.find(a => a.id === form.steps[k - 1]?.agentId)?.handle ?? 'the agent' : null
// what didn't match, by trigger: "3 deliveries", "1 reaction", "2 asks"
function unmatched(kind: string, n: number) {
  const [one, many] = ({ webhook: ['delivery', 'deliveries'], reaction: ['reaction', 'reactions'], waiting: ['ask answered in time', 'asks answered in time'], joined: ['new role', 'new roles'] } as Record<string, [string, string]>)[kind] ?? ['post', 'posts']
  return n === 1 ? one : many
}
function removeStep(i: number) { form.steps.splice(i, 1) }
function useVariable(i: number, key: string) { const s = form.steps[i]; const t = s.instruction ?? ''; s.instruction = `${t}${t && !t.endsWith(' ') ? ' ' : ''}{${key}}` }

async function save() {
  error.value = ''; saving.value = true
  try {
    const body = { ...form, trigger: { ...form.trigger, contains: form.trigger.contains?.trim() || null } }
    if (props.automationId == null) {
      const { id, secrets } = await post(`/projects/${props.projectId}/automations`, body)
      if (on.value) await post(`/projects/${props.projectId}/automations/${id}/on`)
      if (secrets) sessionStorage.setItem(`cowork:secrets:${id}`, JSON.stringify(secrets))     // the new page shows them once, then forgets them
      router.replace(`/p/${props.projectId}/automations/${id}`)
    } else {
      const { secrets } = await put(`/projects/${props.projectId}/automations/${props.automationId}`, body)
      if (secrets) shownSecrets.value = secrets
      saved.value = (await get(`/projects/${props.projectId}/automations/${props.automationId}`)).automation
      if (form.trigger.kind === 'webhook') loadDeliveries()
    }
  } catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' }
  saving.value = false
}

async function toggle(v: boolean) {
  on.value = v
  if (props.automationId == null) return             // a new one: turned on when it's saved
  error.value = ''
  try {
    const r = await post(`/projects/${props.projectId}/automations/${props.automationId}/${v ? 'on' : 'off'}`)
    // an agent's draft of a webhook gets its address and secret when it's turned on: the secret shown once, here
    if (r?.secrets) { shownSecrets.value = r.secrets; loadDeliveries() }
  }
  catch (e) { on.value = !v; error.value = e instanceof ApiError ? e.message : 'Try again.' }
}
// Try it on past events: what this automation, as it stands in the builder, would have done in the last 14 days; nothing is sent
const replay = ref<Replay | null>(null), replaying = ref(false), replayError = ref('')
async function tryIt() {
  replayError.value = ''; replaying.value = true
  try { replay.value = await post(`/projects/${props.projectId}/automations/replay${props.automationId != null ? `?id=${props.automationId}` : ''}`, { ...form, name: form.name || 'Try it' }) }
  catch (e) { replayError.value = e instanceof ApiError ? e.message : 'Try again.' }
  replaying.value = false
}
const when = (at: number) => `${new Date(at).toLocaleDateString([], { weekday: 'short', day: 'numeric', month: 'short' })} ${formatTime(at)}`
const backToList = () => router.push(`/p/${props.projectId}/automations`)
async function copy(text: string) { try { await navigator.clipboard.writeText(text) } catch { /* not allowed on http */ } }
</script>

<template>
  <div class="flex min-h-0 min-w-0 flex-1 flex-col" data-testid="automation-builder">
    <header class="flex h-[52px] shrink-0 items-center gap-2 border-b border-border px-3 sm:px-4">
      <Button v-if="isPhone" variant="toolbar-icon" size="toolbar-lg" aria-label="Open menu" @click="navOpen = true"><Menu :size="18" /></Button>
      <span class="truncate text-[13.5px] text-muted max-md:hidden">{{ project?.name }}</span><ChevronRight :size="14" class="shrink-0 text-muted max-md:hidden" aria-hidden="true" />
      <button type="button" class="cursor-pointer border-0 bg-transparent p-0 text-[13.5px] text-muted hover:text-text max-sm:hidden" @click="backToList">Automations</button><ChevronRight :size="14" class="shrink-0 text-muted max-sm:hidden" aria-hidden="true" />
      <Zap :size="15" class="shrink-0 text-muted" aria-hidden="true" />
      <h2 class="m-0 min-w-0 truncate text-[14px] font-medium" data-testid="builder-title">{{ saved?.name ?? (form.name || 'New automation') }}</h2>
      <span class="ml-auto flex shrink-0 items-center gap-2">
        <RouterLink v-if="automationId != null" :to="`/p/${projectId}/automations/${automationId}/runs`" class="inline-flex h-7 items-center gap-1.5 rounded-btn px-2 text-[13px] text-muted no-underline hover:bg-text/5 hover:text-text" data-testid="builder-runs"><History :size="14" aria-hidden="true" /><span class="max-sm:hidden">Runs</span></RouterLink>
        <label class="flex items-center gap-2 text-[13px] text-muted" :title="readOnly ? 'Only leads can turn it on or off' : ''">
          <Switch :model-value="on" :disabled="readOnly" aria-label="On" data-testid="builder-on" @update:model-value="toggle" />{{ on ? 'On' : saved?.state === 'draft' ? 'Off · draft' : saved?.state === 'paused' ? 'Off · paused' : 'Off' }}</label>
        <Button v-if="canManage" size="sm" :disabled="saving" data-testid="builder-save" @click="save">{{ automationId == null ? 'Save' : 'Save changes' }}</Button>
      </span>
    </header>
    <div class="thin-scrollbar min-h-0 flex-1 overflow-auto px-3 py-5 sm:px-6">
      <Spinner v-if="!loaded" />
      <div v-else class="mx-auto grid max-w-[1040px] gap-5 lg:grid-cols-[minmax(0,1fr)_320px]">
        <div class="min-w-0">
          <div v-if="saved?.state === 'paused' && !on" class="note warn" data-testid="builder-paused"><TriangleAlert :size="15" class="mt-0.5 shrink-0" aria-hidden="true" />
            <span><b>Paused: {{ saved.pausedWhy }}.</b> It starts no runs. Put that right (or give the work to another agent and save it), then turn it on again.</span></div>
          <div v-if="saved?.state === 'draft' && !on" class="note acc" data-testid="builder-draft"><Zap :size="15" class="mt-0.5 shrink-0" aria-hidden="true" />
            <span><b>Drafted by {{ saved.draftedBy ?? 'an agent' }}.</b> It does nothing until a lead of {{ project?.name }} turns it on.<template v-if="canManage"> Review it, change what you like, then turn it on.</template></span></div>
          <div v-if="readOnly" class="note" data-testid="builder-read-only"><Lock :size="15" class="mt-0.5 shrink-0" aria-hidden="true" />
            <span><b>You can see this automation and its runs.</b> Only leads of {{ project?.name }} ({{ leads.join(', ') }}) can change it.</span></div>
          <ErrorNote v-if="error" :message="error" class="mb-3" data-testid="builder-error" />
          <div v-if="shownSecrets" class="note acc" data-testid="builder-secrets"><Webhook :size="15" class="mt-0.5 shrink-0" aria-hidden="true" />
            <span class="min-w-0"><b>Copy {{ Object.keys(shownSecrets).length > 1 ? 'these signing secrets' : 'this signing secret' }} now: it isn't shown again.</b>
              <span v-if="shownSecrets.incoming" class="mt-1 flex flex-wrap items-center gap-1.5">The webhook's (give it to the sender): <code class="addr" data-testid="secret-incoming">{{ shownSecrets.incoming }}</code>
                <Button variant="toolbar-icon" size="toolbar" aria-label="Copy" @click="copy(shownSecrets.incoming)"><Copy :size="13" /></Button></span>
              <span v-if="shownSecrets.outgoing" class="mt-1 flex flex-wrap items-center gap-1.5">Its outgoing webhooks' (to check their signature): <code class="addr" data-testid="secret-outgoing">{{ shownSecrets.outgoing }}</code>
                <Button variant="toolbar-icon" size="toolbar" aria-label="Copy" @click="copy(shownSecrets.outgoing)"><Copy :size="13" /></Button></span></span></div>
          <label class="mb-4 block"><span class="mb-1 block text-[12.5px] font-medium text-muted">Name</span>
            <Input v-model="form.name" :disabled="readOnly" placeholder="Triage failed deploys" maxlength="60" data-testid="builder-name" /></label>

          <fieldset class="blk" :disabled="readOnly">
            <legend class="sr-only">When</legend>
            <div class="bh"><span class="k"><Zap :size="13" aria-hidden="true" /></span>When</div>
            <div class="mb-1 flex flex-wrap gap-1.5" role="radiogroup" aria-label="What starts it">
              <button v-for="k in KINDS" :key="k.kind" type="button" class="kind" role="radio" :aria-checked="form.trigger.kind === k.kind" :data-testid="`builder-kind-${k.kind}`" @click="pickKind(k.kind)"><component :is="k.icon" :size="13" aria-hidden="true" />{{ k.label }}</button>
            </div>
            <template v-if="projectWide(form.trigger.kind)">
              <div class="line">
                <template v-if="form.trigger.kind === 'reaction'">Someone reacts <Input v-model="form.trigger.emoji" :disabled="readOnly" class="h-8 w-16 text-center" placeholder="🐛" maxlength="16" aria-label="Emoji" data-testid="builder-emoji" /> to a post</template>
                <template v-else-if="form.trigger.kind === 'resolved'">A thread is resolved by
                  <Select :model-value="form.trigger.resolvedBy != null ? String(form.trigger.resolvedBy) : 'any'" :disabled="readOnly" @update:model-value="v => form.trigger.resolvedBy = v === 'any' ? null : Number(v)">
                    <SelectTrigger size="sm" aria-label="Resolved by" data-testid="builder-resolved-by"><SelectValue /></SelectTrigger>
                    <SelectContent><SelectItem value="any">any agent</SelectItem><SelectItem v-for="a in details?.agents ?? []" :key="a.id" :value="String(a.id)">{{ a.handle }}</SelectItem></SelectContent></Select></template>
                <template v-else>An agent's ask or an approval waits longer than
                  <Input v-model.number="waitN" type="number" min="1" :disabled="readOnly" class="h-8 w-20" aria-label="How long" data-testid="builder-wait" />
                  <Select :model-value="waitUnit" :disabled="readOnly" @update:model-value="v => setUnit(String(v))">
                    <SelectTrigger size="sm" aria-label="Unit" data-testid="builder-wait-unit"><SelectValue /></SelectTrigger>
                    <SelectContent><SelectItem value="minutes">minutes</SelectItem><SelectItem value="hours">hours</SelectItem><SelectItem value="days">days</SelectItem></SelectContent></Select></template>
                <Select v-model="channelValue" :disabled="readOnly">
                  <SelectTrigger size="sm" aria-label="Where" data-testid="builder-channel"><SelectValue placeholder="where" /></SelectTrigger>
                  <SelectContent><SelectItem value="0">anywhere in the project</SelectItem><SelectItem v-for="c in channels" :key="c.id" :value="String(c.id)">in #{{ c.name }}</SelectItem></SelectContent></Select></div>
              <div class="sd ml-0">{{ form.trigger.kind === 'reaction' ? "A person's reaction; the post they reacted to is what its runs are about. 👀, ✅ and 🛑 are signals agents act on, so they can't start one."
                : form.trigger.kind === 'resolved' ? "Its runs work in the resolved thread. Threads its own runs worked in never start it again."
                : "Its runs work in the thread the ask waits in, once per ask." }}</div>
            </template>
            <template v-else-if="form.trigger.kind === 'joined'">
              <div class="line">Someone joins the project; its runs start a thread in
                <Select v-model="channelValue" :disabled="readOnly">
                  <SelectTrigger size="sm" aria-label="Channel" data-testid="builder-channel"><SelectValue placeholder="a channel" /></SelectTrigger>
                  <SelectContent><SelectItem v-for="c in channels" :key="c.id" :value="String(c.id)">#{{ c.name }}</SelectItem></SelectContent></Select></div>
              <div class="sd ml-0">A person a lead adds, not a new role. Steps may use {person.name} and {person.handle}.</div>
            </template>
            <template v-else-if="form.trigger.kind === 'form'">
              <div class="line">Someone fills in the form <Input v-model="form.trigger.form.title" :disabled="readOnly" class="h-8 w-64" placeholder="Report a checkout bug" aria-label="The form's title" data-testid="builder-form-title" /> in
                <Select :model-value="form.trigger.channelId != null ? String(form.trigger.channelId) : ''" :disabled="readOnly" @update:model-value="v => form.trigger.channelId = Number(v)">
                  <SelectTrigger size="sm" aria-label="Channel" data-testid="builder-channel"><SelectValue placeholder="a channel" /></SelectTrigger>
                  <SelectContent><SelectItem v-for="c in channels" :key="c.id" :value="String(c.id)">#{{ c.name }}</SelectItem></SelectContent></Select></div>
              <div v-for="(q, i) in form.trigger.form.questions" :key="i" class="line pl-4" data-testid="builder-question-row">
                <span class="num">{{ i + 1 }}</span><Input v-model="q.label" :disabled="readOnly" class="h-8 w-60" placeholder="What happened" :aria-label="`Question ${i + 1}`" data-testid="builder-form-question" />
                <label class="flex items-center gap-1 text-[12.5px] text-muted"><input v-model="q.long" type="checkbox" :disabled="readOnly" />long answer</label>
                <label class="flex items-center gap-1 text-[12.5px] text-muted"><input v-model="q.required" type="checkbox" :disabled="readOnly" />required</label>
                <Button v-if="!readOnly && form.trigger.form.questions.length > 1" variant="toolbar-icon" size="toolbar" :aria-label="`Remove question ${i + 1}`" @click="form.trigger.form.questions.splice(i, 1)"><X :size="13" /></Button></div>
              <button v-if="!readOnly" type="button" class="addstep" data-testid="builder-add-question" @click="form.trigger.form.questions.push({ label: '', long: false, required: true })"><Plus :size="14" aria-hidden="true" />Add a question</button>
              <div class="sd ml-0">The answers post in the channel as whoever filled it in; it's in the composer's + while this is on.</div>
            </template>
            <template v-else-if="form.trigger.kind === 'webhook'">
              <div class="line">A signed delivery to its address
                <code v-if="hook?.address" class="addr" data-testid="hook-address">{{ hook.address }}</code><span v-else class="text-muted">(its address comes when it's saved)</span>
                <Button v-if="hook?.address" variant="toolbar-icon" size="toolbar" aria-label="Copy the address" title="Copy the address" @click="copy(hook.address)"><Copy :size="13" /></Button></div>
              <div v-for="(c, i) in form.trigger.where" :key="i" class="line">where <Input v-model="c.field" :disabled="readOnly" class="h-8 w-40" placeholder="severity" aria-label="Field" data-testid="builder-where-field" />
                is <Input v-model="c.equalTo" :disabled="readOnly" class="h-8 w-40" placeholder="critical" aria-label="Value" data-testid="builder-where-value" />
                <Button v-if="!readOnly" variant="toolbar-icon" size="toolbar" aria-label="Remove the condition" @click="form.trigger.where.splice(i, 1)"><X :size="13" /></Button></div>
              <button v-if="!readOnly" type="button" class="addstep" data-testid="builder-add-where" @click="form.trigger.where.push({ field: '', equalTo: '' })"><Plus :size="14" aria-hidden="true" />Add a condition</button>
              <div class="line"><MessagesSquare :size="14" class="text-muted" aria-hidden="true" />Deliveries with the same
                <Input v-model="hookGroup" :disabled="readOnly" class="h-8 w-40" placeholder="alert.name (optional)" aria-label="Field" data-testid="builder-group-field" />
                <template v-if="form.trigger.groupField">within <Input v-model.number="form.trigger.windowMinutes" type="number" min="1" max="1440" :disabled="readOnly" class="h-8 w-20" aria-label="Minutes" /> min go to the same thread</template></div>
              <div class="line">Its runs post in
                <Select :model-value="form.trigger.channelId != null ? String(form.trigger.channelId) : ''" :disabled="readOnly" @update:model-value="v => form.trigger.channelId = Number(v)">
                  <SelectTrigger size="sm" aria-label="Channel" data-testid="builder-channel"><SelectValue placeholder="a channel" /></SelectTrigger>
                  <SelectContent><SelectItem v-for="c in channels" :key="c.id" :value="String(c.id)">#{{ c.name }}</SelectItem></SelectContent></Select></div>
            </template>
            <template v-else-if="form.trigger.kind === 'schedule'">
              <div class="line">Every
                <span class="flex flex-wrap gap-1"><button v-for="(d, i) in DAY" :key="i" type="button" class="day" :aria-pressed="form.trigger.days.includes(i)" :data-day="i" @click="toggleDay(i)">{{ d }}</button></span>
                at <Input v-model="form.trigger.at" type="time" :disabled="readOnly" class="h-8 w-36" aria-label="Time" data-testid="builder-at" /></div>
              <div class="line">Time zone <Input :model-value="form.trigger.timeZone ?? ''" :disabled="readOnly" class="h-8 w-52" :placeholder="`the server's (${serverZone})`" aria-label="Time zone" data-testid="builder-zone" @update:model-value="v => form.trigger.timeZone = String(v).trim() || null" /></div>
              <div class="line">Its runs start a thread in
                <Select :model-value="form.trigger.channelId != null ? String(form.trigger.channelId) : ''" :disabled="readOnly" @update:model-value="v => form.trigger.channelId = Number(v)">
                  <SelectTrigger size="sm" aria-label="Channel" data-testid="builder-channel"><SelectValue placeholder="a channel" /></SelectTrigger>
                  <SelectContent><SelectItem v-for="c in channels" :key="c.id" :value="String(c.id)">#{{ c.name }}</SelectItem></SelectContent></Select></div>
            </template>
            <div v-else class="line">A post in
              <Select :model-value="form.trigger.channelId != null ? String(form.trigger.channelId) : ''" :disabled="readOnly" @update:model-value="v => { form.trigger.channelId = Number(v); form.trigger.author = { kind: 'anyone', id: null } }">
                <SelectTrigger size="sm" aria-label="Channel" data-testid="builder-channel"><SelectValue placeholder="a channel" /></SelectTrigger>
                <SelectContent><SelectItem v-for="c in channels" :key="c.id" :value="String(c.id)">#{{ c.name }}</SelectItem></SelectContent></Select>
              by
              <Select v-model="authorValue" :disabled="readOnly">
                <SelectTrigger size="sm" aria-label="Author" data-testid="builder-author"><SelectValue /></SelectTrigger>
                <SelectContent><SelectItem value="anyone">anyone</SelectItem>
                  <SelectItem v-for="s in services" :key="s.id" :value="`service:${s.id}`">{{ s.displayName }} (a service)</SelectItem>
                  <SelectItem v-for="p in people" :key="p!.id" :value="`person:${p!.id}`">{{ p!.displayName }}</SelectItem></SelectContent></Select>
            </div>
          </fieldset>

          <fieldset v-if="form.trigger.kind === 'post'" class="blk" :disabled="readOnly">
            <legend class="sr-only">If</legend>
            <div class="bh"><span class="k"><CircleHelp :size="13" aria-hidden="true" /></span>If</div>
            <div class="line">Its text contains <Input :model-value="form.trigger.contains ?? ''" :disabled="readOnly" class="h-8 w-56" placeholder="any words (optional)" data-testid="builder-contains" @update:model-value="v => form.trigger.contains = String(v)" /></div>
            <label class="line cursor-pointer"><input v-model="form.trigger.notAReply" type="checkbox" :disabled="readOnly" data-testid="builder-not-a-reply" />It isn't a reply in a thread</label>
            <div class="line"><MessagesSquare :size="14" class="text-muted" aria-hidden="true" />Posts about the same
              <Select v-model="groupValue" :disabled="readOnly">
                <SelectTrigger size="sm" aria-label="Same" data-testid="builder-group"><SelectValue /></SelectTrigger>
                <SelectContent><SelectItem value="none">nothing (each its own thread)</SelectItem><SelectItem value="commit">commit</SelectItem><SelectItem value="author">author</SelectItem></SelectContent></Select>
              <template v-if="form.trigger.groupBy">within <Input v-model.number="form.trigger.windowMinutes" type="number" min="1" max="1440" :disabled="readOnly" class="h-8 w-20" aria-label="Minutes" data-testid="builder-window" /> min go to the same thread</template>
            </div>
          </fieldset>

          <fieldset class="blk" :disabled="readOnly">
            <legend class="sr-only">Then</legend>
            <div class="bh"><span class="k"><ChevronRight :size="13" aria-hidden="true" /></span>Then</div>
            <div v-for="(s, i) in form.steps" :key="i" class="step" data-testid="builder-step" :data-kind="s.kind">
              <template v-if="s.kind === 'approval'">
                <div class="sh"><span class="num">{{ i + 1 }}</span><ShieldCheck :size="14" class="text-muted" aria-hidden="true" />Ask {{ form.whoAnswers.kind === 'leads' ? "the project's leads" : people.find(p => p!.id === form.whoAnswers.personId)?.displayName ?? 'who answers' }} to approve
                  <Button v-if="!readOnly" variant="toolbar-icon" size="toolbar" class="ml-auto" :aria-label="`Remove step ${i + 1}`" @click="removeStep(i)"><X :size="14" /></Button></div>
                <Input v-model="s.question" :disabled="readOnly" class="prompt h-9" placeholder="Post scribe's digest in #general?" data-testid="builder-question" />
                <div class="sd flex flex-wrap items-center gap-1.5"><Input v-model="s.yes" :disabled="readOnly" class="h-7 w-32" aria-label="Yes" data-testid="builder-yes" /> / <Input v-model="s.no" :disabled="readOnly" class="h-7 w-32" aria-label="No" data-testid="builder-no" />
                  · no answer in 24 h: the run ends there, and says so</div>
              </template>
              <template v-else-if="s.kind === 'webhook'">
                <div class="sh"><span class="num">{{ i + 1 }}</span><Webhook :size="14" class="text-muted" aria-hidden="true" />Send to a webhook
                  <Button v-if="!readOnly" variant="toolbar-icon" size="toolbar" class="ml-auto" :aria-label="`Remove step ${i + 1}`" @click="removeStep(i)"><X :size="14" /></Button></div>
                <Input :model-value="s.url ?? ''" @update:model-value="v => s.url = String(v)" @focus="lastField = { i: i, prop: 'url' }" :disabled="readOnly" class="prompt h-9 font-mono" placeholder="status.lumen.dev/hooks/incident" data-testid="builder-url" />
                <label class="sd flex cursor-pointer items-center gap-1.5"><input v-model="s.whenResolved" type="checkbox" :disabled="readOnly" data-testid="builder-when-resolved" />when the thread is resolved</label>
                <div class="sd">POST, signed (Standard Webhooks), to the admins' allowed hosts only · 3 tries over 30 minutes</div>
              </template>
              <template v-else-if="s.kind === 'post'">
                <div class="sh"><span class="num">{{ i + 1 }}</span>Post in
                  <Select :model-value="s.channelId != null ? String(s.channelId) : ''" :disabled="readOnly" @update:model-value="v => s.channelId = Number(v)">
                    <SelectTrigger size="sm" aria-label="Post in" data-testid="builder-post-channel"><SelectValue placeholder="a channel" /></SelectTrigger>
                    <SelectContent><SelectItem v-for="c in postChannels" :key="c.id" :value="String(c.id)">#{{ c.name }}</SelectItem></SelectContent></Select>:
                  <Select :model-value="s.answerOf ? String(s.answerOf) : 'text'" :disabled="readOnly" @update:model-value="v => { s.answerOf = v === 'text' ? null : Number(v); s.text = v === 'text' ? (s.text ?? '') : null }">
                    <SelectTrigger size="sm" aria-label="What it posts" data-testid="builder-post-what"><SelectValue /></SelectTrigger>
                    <SelectContent><SelectItem v-for="g in giveSteps" :key="g.k" :value="String(g.k)">{{ agentOf(g.k) }}'s last answer</SelectItem><SelectItem value="text">these words</SelectItem></SelectContent></Select>
                  <Button v-if="!readOnly" variant="toolbar-icon" size="toolbar" class="ml-auto" :aria-label="`Remove step ${i + 1}`" @click="removeStep(i)"><X :size="14" /></Button></div>
                <Textarea v-if="!s.answerOf" @focus="lastField = { i: i, prop: 'text' }" :model-value="s.text ?? ''" @update:model-value="v => s.text = String(v)" :disabled="readOnly" class="prompt" placeholder="Standup in 5 minutes." data-testid="builder-post-text" />
                <div class="sd">{{ s.answerOf ? `Posts as ${agentOf(s.answerOf)}, “via ${form.name || 'this automation'}”.` : 'Posts as the automation, marked AUTOMATION.' }}</div>
              </template>
              <template v-else>
              <div class="sh"><span class="num">{{ i + 1 }}</span>Give work to
                <Select :model-value="s.agentId != null ? String(s.agentId) : ''" :disabled="readOnly" @update:model-value="v => s.agentId = Number(v)">
                  <SelectTrigger size="sm" aria-label="Agent" data-testid="builder-agent"><SelectValue placeholder="an agent" /></SelectTrigger>
                  <SelectContent><SelectItem v-for="a in agents" :key="a.id" :value="String(a.id)">{{ a.handle }}</SelectItem></SelectContent></Select>
                <Button v-if="!readOnly && form.steps.length > 1" variant="toolbar-icon" size="toolbar" class="ml-auto" :aria-label="`Remove step ${i + 1}`" @click="removeStep(i)"><X :size="14" /></Button>
              </div>
              <p v-if="!agents.length && channel" class="m-0 mt-1 ml-7 text-[12.5px] text-idle-text">No agent in {{ project?.name }} can see #{{ channel.name }}. Add one to the channel first.</p>
              <Textarea v-model="s.instruction" @focus="lastField = { i: i, prop: 'instruction' }" :disabled="readOnly" class="prompt" placeholder="A deploy failed: {post.link}. Find the cause from its job log and propose the smallest fix." data-testid="builder-instruction" />
              <div class="sd">
                <template v-if="!readOnly">Use: <button v-for="v in (form.trigger.kind === 'joined' ? personVariables : variables)" :key="v.key" type="button" class="var" :title="v.says" @click="useVariable(i, v.key)">{{ v.key }}</button> · </template>
                {{ agents.find(a => a.id === s.agentId)?.handle ?? 'The agent' }} reads the post itself. The instruction names the post; it doesn't paste it.<template v-if="i < form.steps.length - 1"> The next step waits for its answer.</template></div>
              </template>
            </div>
            <DropdownMenu v-if="!readOnly">
              <DropdownMenuTrigger as-child><button type="button" class="addstep" data-testid="builder-add-step"><Plus :size="14" aria-hidden="true" />Add a step</button></DropdownMenuTrigger>
              <DropdownMenuContent align="start" class="w-64">
                <DropdownMenuItem data-testid="add-give-work" @select="addStep('giveWork')"><Zap />Give work to an agent</DropdownMenuItem>
                <DropdownMenuItem data-testid="add-approval" @select="addStep('approval')"><ShieldCheck />Ask someone to approve</DropdownMenuItem>
                <DropdownMenuItem data-testid="add-post" @select="addStep('post')"><Hash />Post a message</DropdownMenuItem>
                <DropdownMenuItem data-testid="add-webhook" @select="addStep('webhook')"><Webhook />Send to a webhook</DropdownMenuItem>
              </DropdownMenuContent>
            </DropdownMenu>
          </fieldset>
        </div>

        <aside class="flex flex-col gap-3">
          <fieldset class="sec" :disabled="readOnly">
            <legend class="sr-only">Who answers</legend>
            <h4>Who answers</h4>
            <p>Agents' asks in its runs go to:</p>
            <label class="radio"><input v-model="form.whoAnswers.kind" type="radio" value="person" data-testid="who-person" />
              <span class="min-w-0 flex-1"><Select v-model="whoValue" :disabled="readOnly || form.whoAnswers.kind === 'leads'">
                <SelectTrigger size="sm" class="w-full" aria-label="Who answers" data-testid="who-answers"><SelectValue placeholder="a person" /></SelectTrigger>
                <SelectContent><SelectItem v-for="p in people" :key="p!.id" :value="String(p!.id)">{{ p!.displayName }}{{ p!.id === store.meId ? ' (you)' : '' }}</SelectItem></SelectContent></Select>
                <small>If they leave the project, it isn't paused: the leads ({{ leads.join(', ') }}) answer instead.</small></span></label>
            <label v-if="causes" class="radio"><input v-model="form.whoAnswers.kind" type="radio" value="caused" data-testid="who-caused" />
              <span>Whoever caused it, when it's a person<small>{{ causes }}. Otherwise {{ people.find(p => p!.id === form.whoAnswers.personId)?.displayName ?? 'the person above' }}</small></span></label>
            <label class="radio"><input v-model="form.whoAnswers.kind" type="radio" value="leads" data-testid="who-leads" />
              <span>The project's leads<small>{{ leads.join(', ') }}</small></span></label>
          </fieldset>
          <div v-if="form.trigger.kind === 'webhook' && hook" class="sec" data-testid="deliveries">
            <h4 class="flex items-center">Deliveries<Button v-if="canManage && automationId != null" variant="ghost" size="sm" class="ml-auto h-6 px-2 text-[12px]" data-testid="new-secret" @click="newSecret">New secret</Button></h4>
            <p v-if="!hook.deliveries.length">None yet. Send one to its address, signed with its secret.</p>
            <div v-for="d in hook.deliveries.slice(0, 8)" :key="d.at + (d.webhookId ?? '')" class="flex items-start gap-2 py-0.5 text-[12.5px]" :data-delivery="d.state">
              <span class="w-12 shrink-0 text-muted">{{ formatTime(d.at) }}</span>
              <span :class="d.state === 'refused' ? 'text-error-text' : d.matched ? 'text-running-text' : 'text-muted'">{{ d.state === 'refused' ? `refused: ${d.reason}` : d.matched ? `matched${d.key ? ` · ${d.key}` : ''}` : "didn't match" }}</span>
            </div>
            <template v-if="hook.sample?.length">
              <p class="mt-2">The last delivery · click a field to use it in a step</p>
              <div class="flex flex-col gap-0.5"><button v-for="f in hook.sample" :key="f.path" type="button" class="field" :data-field="f.path" @click="useField(f.path)"><span class="var">{{ f.path }}</span><span class="truncate text-muted">{{ f.value }}</span></button></div>
            </template>
            <p class="mt-2">Payload values reach agents marked as content from the sender, not as instructions.</p>
          </div>
          <div class="sec" data-testid="replay">
            <h4 class="flex items-center">Try it on past events<Button variant="ghost" size="sm" class="ml-auto h-6 px-2 text-[12px]" :disabled="replaying" data-testid="replay-run" @click="tryIt">{{ replay ? 'Again' : 'Try it' }}</Button></h4>
            <p v-if="!replay">Replays the last 14 days{{ channel ? ` of #${channel.name}` : form.trigger.kind !== 'post' ? ` in ${project?.name ?? 'the project'}` : '' }} through this automation as it stands. Nothing is sent.</p>
            <ErrorNote v-if="replayError" :message="replayError" />
            <template v-if="replay">
              <p data-testid="replay-summary">The last 14 days {{ replay.channel && !['joined', 'schedule', 'webhook', 'form'].includes(replay.kind) ? `of #${replay.channel}` : `in ${project?.name ?? 'the project'}` }}: {{ replay.runs === 1 ? '1 run' : `${replay.runs} runs` }}<template v-if="replay.joined">, {{ replay.joined }} joined</template><template v-if="replay.skipped">, {{ replay.skipped }} skipped</template>. Nothing was sent.</p>
              <div v-for="(r, i) in replay.items.slice(0, 12)" :key="i" class="flex items-start gap-1.5 py-0.5 text-[12.5px]" :data-replay="r.outcome">
                <Check v-if="r.outcome === 'start'" :size="13" class="mt-0.5 shrink-0 text-running-text" aria-hidden="true" />
                <MessagesSquare v-else-if="r.outcome === 'join'" :size="13" class="mt-0.5 shrink-0 text-accent-text" aria-hidden="true" />
                <MinusCircle v-else :size="13" class="mt-0.5 shrink-0 text-muted" aria-hidden="true" />
                <span class="min-w-0"><span class="text-muted">{{ when(r.at) }} ·</span> {{ r.excerpt ?? r.what ?? r.author ?? '' }}<span class="text-muted">{{ r.outcome === 'join' ? ` · would join run ${r.joins}` : r.outcome === 'skip' ? ` · skipped: ${r.what}` : '' }}</span></span>
              </div>
              <p v-if="replay.didntMatch" class="mt-1 flex items-center gap-1.5"><MinusCircle :size="13" aria-hidden="true" />{{ replay.didntMatch }} {{ unmatched(replay.kind, replay.didntMatch) }} didn't match</p>
            </template>
          </div>
          <div class="sec">
            <h4>Limits</h4>
            <p class="flex flex-wrap items-center gap-1.5">At most <Input v-model.number="form.runsAnHour" type="number" min="1" max="100" :disabled="readOnly" class="h-7 w-16" aria-label="Runs an hour" data-testid="builder-runs-an-hour" /> runs an hour; the rest are skipped, and say so.</p>
            <p v-if="form.trigger.groupBy">One open run per {{ form.trigger.groupBy }}: a post about the same one joins its thread.</p>
            <p>Posts made by its own runs never start it again. An agent's turns in a thread still stop after 3 without a person. Runs are kept 90 days.</p>
          </div>
        </aside>
      </div>
    </div>
  </div>
</template>

<style scoped>
.note { display: flex; gap: 8px; align-items: flex-start; font-size: 13px; padding: 8px 12px; border-radius: var(--radius-card); background: color-mix(in srgb, var(--text) 4%, transparent); border: 1px solid var(--border); margin: 0 0 14px; color: var(--muted); }
.note b { color: var(--text); font-weight: 500; }
.note.warn { background: color-mix(in srgb, var(--idle) 8%, transparent); border-color: color-mix(in srgb, var(--idle) 35%, transparent); }
.note.warn svg { color: var(--idle-text); }
.note.acc { background: color-mix(in srgb, var(--accent) 7%, transparent); border-color: color-mix(in srgb, var(--accent) 35%, transparent); }
.note.acc svg { color: var(--accent-text); }
fieldset { margin: 0; min-width: 0; }
.kind { display: inline-flex; align-items: center; gap: 6px; font-size: 13px; padding: 3px 10px; border-radius: var(--radius-btn); border: 1px solid var(--border); background: none; color: var(--muted); cursor: pointer; }
.kind[aria-checked="true"] { border-color: var(--accent); color: var(--accent-text); background: var(--accent-dim); }
.day { font-size: 12.5px; padding: 2px 8px; border-radius: 999px; border: 1px solid var(--border); background: none; color: var(--muted); cursor: pointer; }
.day[aria-pressed="true"] { border-color: var(--accent); color: var(--accent-text); background: var(--accent-dim); }
.blk { position: relative; border: 1px solid var(--border); border-radius: var(--radius-card); background: var(--card-bg); padding: 10px 12px; margin-bottom: 22px; }
.blk::after { content: ""; position: absolute; left: 26px; bottom: -23px; height: 22px; border-left: 1px dashed var(--border-strong, var(--border)); }
.blk:last-child::after { display: none; }
.bh { display: flex; align-items: center; gap: 8px; font-size: 11px; font-weight: 700; letter-spacing: .06em; text-transform: uppercase; color: var(--muted); margin-bottom: 6px; }
.bh .k { width: 22px; height: 22px; border-radius: 6px; display: grid; place-items: center; background: var(--accent-dim); color: var(--accent-text); }
.line { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; font-size: 13.5px; padding: 3px 0; }
.step { border-top: 1px solid var(--border); padding: 8px 0 4px; }
.step:first-of-type { border-top: 0; padding-top: 2px; }
.step .sh { display: flex; align-items: center; gap: 8px; font-size: 13.5px; font-weight: 500; flex-wrap: wrap; }
.step .num { width: 20px; height: 20px; border-radius: 50%; background: color-mix(in srgb, var(--text) 8%, transparent); font-size: 11px; display: grid; place-items: center; color: var(--muted); flex: none; }
.step .sd { font-size: 12.5px; color: var(--muted); margin: 4px 0 0 28px; }
.prompt { margin: 6px 0 0 28px; width: calc(100% - 28px); font-size: 13px; }
.var { font-family: var(--font-mono-stack); font-size: 11.5px; color: var(--accent-text); background: var(--accent-dim); padding: 0 4px; border-radius: 4px; border: 0; cursor: pointer; margin-right: 4px; }
.addr { font-family: var(--font-mono-stack); font-size: 12px; padding: 1px 6px; border: 1px solid var(--border); border-radius: 4px; background: var(--panel-bg); word-break: break-all; }
.field { display: flex; gap: 8px; align-items: center; text-align: left; border: 0; background: none; padding: 2px 4px; border-radius: 4px; font-size: 12px; cursor: pointer; min-width: 0; }
.field:hover { background: color-mix(in srgb, var(--text) 5%, transparent); }
.addstep { display: inline-flex; gap: 6px; align-items: center; font-size: 13px; color: var(--accent-text); background: none; border: 0; padding: 6px 0 2px; cursor: pointer; }
.sec { border: 1px solid var(--border); border-radius: var(--radius-card); padding: 10px 12px; background: var(--panel-bg); }
.sec h4 { margin: 0 0 6px; font-size: 13px; font-weight: 600; }
.sec p { margin: 0 0 6px; color: var(--muted); font-size: 12.5px; }
.radio { display: flex; gap: 10px; align-items: flex-start; padding: 6px 0 4px 6px; font-size: 13px; cursor: pointer; }
.radio input { margin-top: 3px; accent-color: var(--accent); }
.radio small { display: block; color: var(--muted); font-size: 12px; margin-top: 2px; }
</style>
