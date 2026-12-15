<script setup lang="ts">
import { computed, onMounted, reactive, ref } from 'vue'
import { useRouter } from 'vue-router'
import { ChevronRight, CircleHelp, Clock, Hash, History, Lock, Menu, MessagesSquare, Plus, ShieldCheck, X, Zap } from 'lucide-vue-next'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import { get, post, put, ApiError } from '../../api'
import { store, memberById } from '../../store'
import { isPhone, navOpen } from '../../layout'
import { variables, type AutomationBody, type AutomationView } from '../../automations'
import { Button } from '@/components/ui/button'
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
  trigger: { kind: 'post', channelId: null, author: { kind: 'anyone', id: null }, contains: null, notAReply: true, groupBy: null, windowMinutes: 30, days: [5], at: '16:00', timeZone: null },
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
    groupBy: a.trigger.groupBy, windowMinutes: a.trigger.windowMinutes, days: a.trigger.days ?? [5], at: a.trigger.at ?? '16:00', timeZone: a.trigger.timeZone ?? null }
  form.runsAnHour = a.runsAnHour
  form.steps = a.steps.map(s => ({ kind: s.kind, agentId: s.agentId ?? null, instruction: s.instruction ?? '', question: s.question ?? '', yes: s.yes ?? '', no: s.no ?? '',
    channelId: s.channelId ?? null, text: s.text ?? null, answerOf: s.answerOf ?? null }))
  form.whoAnswers = { kind: a.whoAnswers.kind, personId: a.whoAnswers.personId }
  on.value = a.state === 'on'
}

const channel = computed(() => store.channels.find(c => c.id === form.trigger.channelId) ?? null)
const people = computed(() => (details.value?.people ?? []).map(p => memberById(p.id)).filter(m => m && !m.removed))
// agents a step can give work to: enabled in the project and able to see the watched channel (Give work doesn't check the channel)
const agents = computed(() => (details.value?.agents ?? []).filter(a => channel.value?.memberIds.includes(a.id)))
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

function addStep(kind: 'giveWork' | 'approval' | 'post') {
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
function removeStep(i: number) { form.steps.splice(i, 1) }
function useVariable(i: number, key: string) { const s = form.steps[i]; const t = s.instruction ?? ''; s.instruction = `${t}${t && !t.endsWith(' ') ? ' ' : ''}{${key}}` }

async function save() {
  error.value = ''; saving.value = true
  try {
    const body = { ...form, trigger: { ...form.trigger, contains: form.trigger.contains?.trim() || null } }
    if (props.automationId == null) {
      const { id } = await post(`/projects/${props.projectId}/automations`, body)
      if (on.value) await post(`/projects/${props.projectId}/automations/${id}/on`)
      router.replace(`/p/${props.projectId}/automations/${id}`)
    } else {
      await put(`/projects/${props.projectId}/automations/${props.automationId}`, body)
      saved.value = (await get(`/projects/${props.projectId}/automations/${props.automationId}`)).automation
    }
  } catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' }
  saving.value = false
}

async function toggle(v: boolean) {
  on.value = v
  if (props.automationId == null) return             // a new one: turned on when it's saved
  error.value = ''
  try { await post(`/projects/${props.projectId}/automations/${props.automationId}/${v ? 'on' : 'off'}`) }
  catch (e) { on.value = !v; error.value = e instanceof ApiError ? e.message : 'Try again.' }
}
const backToList = () => router.push(`/p/${props.projectId}/automations`)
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
          <Switch :model-value="on" :disabled="readOnly" aria-label="On" data-testid="builder-on" @update:model-value="toggle" />{{ on ? 'On' : saved?.state === 'draft' ? 'Off · draft' : 'Off' }}</label>
        <Button v-if="canManage" size="sm" :disabled="saving" data-testid="builder-save" @click="save">{{ automationId == null ? 'Save' : 'Save changes' }}</Button>
      </span>
    </header>
    <div class="thin-scrollbar min-h-0 flex-1 overflow-auto px-3 py-5 sm:px-6">
      <Spinner v-if="!loaded" />
      <div v-else class="mx-auto grid max-w-[1040px] gap-5 lg:grid-cols-[minmax(0,1fr)_320px]">
        <div class="min-w-0">
          <div v-if="saved?.state === 'draft' && !on" class="note acc" data-testid="builder-draft"><Zap :size="15" class="mt-0.5 shrink-0" aria-hidden="true" />
            <span><b>Drafted by {{ saved.draftedBy ?? 'an agent' }}.</b> It does nothing until a lead of {{ project?.name }} turns it on.<template v-if="canManage"> Review it, change what you like, then turn it on.</template></span></div>
          <div v-if="readOnly" class="note" data-testid="builder-read-only"><Lock :size="15" class="mt-0.5 shrink-0" aria-hidden="true" />
            <span><b>You can see this automation and its runs.</b> Only leads of {{ project?.name }} ({{ leads.join(', ') }}) can change it.</span></div>
          <ErrorNote v-if="error" :message="error" class="mb-3" data-testid="builder-error" />
          <label class="mb-4 block"><span class="mb-1 block text-[12.5px] font-medium text-muted">Name</span>
            <Input v-model="form.name" :disabled="readOnly" placeholder="Triage failed deploys" maxlength="60" data-testid="builder-name" /></label>

          <fieldset class="blk" :disabled="readOnly">
            <legend class="sr-only">When</legend>
            <div class="bh"><span class="k"><Zap :size="13" aria-hidden="true" /></span>When</div>
            <div class="mb-1 flex gap-1.5" role="radiogroup" aria-label="What starts it">
              <button type="button" class="kind" role="radio" :aria-checked="form.trigger.kind === 'post'" data-testid="builder-kind-post" @click="form.trigger.kind = 'post'"><Hash :size="13" aria-hidden="true" />A post in a channel</button>
              <button type="button" class="kind" role="radio" :aria-checked="form.trigger.kind === 'schedule'" data-testid="builder-kind-schedule" @click="form.trigger.kind = 'schedule'"><Clock :size="13" aria-hidden="true" />A schedule</button>
            </div>
            <template v-if="form.trigger.kind === 'schedule'">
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
              <template v-else-if="s.kind === 'post'">
                <div class="sh"><span class="num">{{ i + 1 }}</span>Post in
                  <Select :model-value="s.channelId != null ? String(s.channelId) : ''" :disabled="readOnly" @update:model-value="v => s.channelId = Number(v)">
                    <SelectTrigger size="sm" aria-label="Post in" data-testid="builder-post-channel"><SelectValue placeholder="a channel" /></SelectTrigger>
                    <SelectContent><SelectItem v-for="c in postChannels" :key="c.id" :value="String(c.id)">#{{ c.name }}</SelectItem></SelectContent></Select>:
                  <Select :model-value="s.answerOf ? String(s.answerOf) : 'text'" :disabled="readOnly" @update:model-value="v => { s.answerOf = v === 'text' ? null : Number(v); s.text = v === 'text' ? (s.text ?? '') : null }">
                    <SelectTrigger size="sm" aria-label="What it posts" data-testid="builder-post-what"><SelectValue /></SelectTrigger>
                    <SelectContent><SelectItem v-for="g in giveSteps" :key="g.k" :value="String(g.k)">{{ agentOf(g.k) }}'s last answer</SelectItem><SelectItem value="text">these words</SelectItem></SelectContent></Select>
                  <Button v-if="!readOnly" variant="toolbar-icon" size="toolbar" class="ml-auto" :aria-label="`Remove step ${i + 1}`" @click="removeStep(i)"><X :size="14" /></Button></div>
                <Textarea v-if="!s.answerOf" :model-value="s.text ?? ''" @update:model-value="v => s.text = String(v)" :disabled="readOnly" class="prompt" placeholder="Standup in 5 minutes." data-testid="builder-post-text" />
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
              <Textarea v-model="s.instruction" :disabled="readOnly" class="prompt" placeholder="A deploy failed: {post.link}. Find the cause from its job log and propose the smallest fix." data-testid="builder-instruction" />
              <div class="sd">
                <template v-if="!readOnly">Use: <button v-for="v in variables" :key="v.key" type="button" class="var" :title="v.says" @click="useVariable(i, v.key)">{{ v.key }}</button> · </template>
                {{ agents.find(a => a.id === s.agentId)?.handle ?? 'The agent' }} reads the post itself. The instruction names the post; it doesn't paste it.<template v-if="i < form.steps.length - 1"> The next step waits for its answer.</template></div>
              </template>
            </div>
            <DropdownMenu v-if="!readOnly">
              <DropdownMenuTrigger as-child><button type="button" class="addstep" data-testid="builder-add-step"><Plus :size="14" aria-hidden="true" />Add a step</button></DropdownMenuTrigger>
              <DropdownMenuContent align="start" class="w-64">
                <DropdownMenuItem data-testid="add-give-work" @select="addStep('giveWork')"><Zap />Give work to an agent</DropdownMenuItem>
                <DropdownMenuItem data-testid="add-approval" @select="addStep('approval')"><ShieldCheck />Ask someone to approve</DropdownMenuItem>
                <DropdownMenuItem data-testid="add-post" @select="addStep('post')"><Hash />Post a message</DropdownMenuItem>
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
              <span class="min-w-0 flex-1"><Select v-model="whoValue" :disabled="readOnly || form.whoAnswers.kind !== 'person'">
                <SelectTrigger size="sm" class="w-full" aria-label="Who answers" data-testid="who-answers"><SelectValue placeholder="a person" /></SelectTrigger>
                <SelectContent><SelectItem v-for="p in people" :key="p!.id" :value="String(p!.id)">{{ p!.displayName }}{{ p!.id === store.meId ? ' (you)' : '' }}</SelectItem></SelectContent></Select>
                <small>If they leave the project, the leads ({{ leads.join(', ') }}).</small></span></label>
            <label class="radio"><input v-model="form.whoAnswers.kind" type="radio" value="leads" data-testid="who-leads" />
              <span>The project's leads<small>{{ leads.join(', ') }}</small></span></label>
          </fieldset>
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
.addstep { display: inline-flex; gap: 6px; align-items: center; font-size: 13px; color: var(--accent-text); background: none; border: 0; padding: 6px 0 2px; cursor: pointer; }
.sec { border: 1px solid var(--border); border-radius: var(--radius-card); padding: 10px 12px; background: var(--panel-bg); }
.sec h4 { margin: 0 0 6px; font-size: 13px; font-weight: 600; }
.sec p { margin: 0 0 6px; color: var(--muted); font-size: 12.5px; }
.radio { display: flex; gap: 10px; align-items: flex-start; padding: 6px 0 4px 6px; font-size: 13px; cursor: pointer; }
.radio input { margin-top: 3px; accent-color: var(--accent); }
.radio small { display: block; color: var(--muted); font-size: 12px; margin-top: 2px; }
</style>
