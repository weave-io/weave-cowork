<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { Check, Lock, Zap } from 'lucide-vue-next'
import { get } from '../../api'
import { store, memberById } from '../../store'
import { sentence, type AutomationPostMeta, type AutomationView } from '../../automations'
import { formatTime } from '@/lib/format'
import { Button } from '@/components/ui/button'

// An agent's draft of an automation, in the thread it drafted it in (the prototype's step 14): what it would do, in one sentence, and who
// answers. It does nothing until a lead of the project turns it on: leads get "Review and turn on" (the builder), everyone else whom it waits for.
const props = defineProps<{ postId: number; meta: AutomationPostMeta }>()
const router = useRouter()
const view = ref<AutomationView | null>(null), leads = ref<string[]>([]), gone = ref(false)
async function load() {
  try { const r = await get(`/projects/${props.meta.projectId}/automations/${props.meta.id}`); view.value = r.automation; leads.value = r.leads }
  catch { gone.value = true }
}
onMounted(load)
watch(() => store.automations.find(a => a.id === props.meta.id)?.state, load)
const project = computed(() => store.projects.find(p => p.id === props.meta.projectId))
const isLead = computed(() => project.value?.role === 'lead')
const by = computed(() => memberById(props.meta.draftedBy ?? 0)?.handle ?? 'an agent')
const route = computed(() => `/p/${props.meta.projectId}/automations/${props.meta.id}`)
const next = (at: number) => `${new Date(at).toLocaleDateString([], { weekday: 'short', day: 'numeric', month: 'short' })}, ${formatTime(at)}`
</script>

<template>
  <div class="draftcard my-1.5 ml-[54px] max-w-[560px]" :data-post="postId" data-testid="draft-card" :data-state="view?.state">
    <div class="flex items-center gap-1.5 text-[11px] font-semibold tracking-[0.05em] text-accent-text uppercase"><Zap :size="13" aria-hidden="true" />Automation draft · by {{ by }}</div>
    <RouterLink :to="route" class="mt-0.5 block text-[14px] font-semibold text-text no-underline hover:underline" data-testid="draft-name">{{ meta.name }}</RouterLink>
    <p v-if="gone" class="m-0 text-[12.5px] text-muted">This draft was removed.</p>
    <template v-else-if="view">
      <p class="m-0 text-[13px] text-muted" data-testid="draft-sentence">{{ sentence(view) }} Asks go to {{ view.whoAnswers.kind === 'leads' ? 'the leads' : view.whoAnswers.name }}.</p>
      <ol v-if="view.trigger.kind === 'form' && view.trigger.form?.questions.length" class="m-0 mt-1.5 flex list-none flex-col gap-0.5 p-0 text-[12.5px]" data-testid="draft-questions">
        <li v-for="(q, i) in view.trigger.form.questions" :key="i" class="flex items-baseline gap-1.5"><span class="num">{{ i + 1 }}</span>{{ q.label }}<span class="text-muted">{{ q.long ? 'long answer' : 'short answer' }}{{ q.required ? '' : ' · optional' }}</span></li>
      </ol>
      <p v-if="view.trigger.kind === 'webhook' && view.state !== 'on'" class="m-0 mt-1 text-[12.5px] text-muted" data-testid="draft-webhook">Its address and signing secret come when a lead turns it on; the secret is shown once.</p>
      <div class="mt-2 flex flex-wrap items-center gap-2">
        <template v-if="view.state === 'on'"><span class="pill on"><Check :size="12" aria-hidden="true" />on</span>
          <span class="text-[12.5px] text-muted" data-testid="draft-on">turned on<template v-if="view.nextDue"> · next run {{ next(view.nextDue) }}</template></span></template>
        <Button v-else-if="isLead" size="sm" data-testid="draft-review" @click="router.push(route)">Review and turn on</Button>
        <span v-else class="inline-flex items-center gap-1 text-[12.5px] text-muted" data-testid="draft-waiting"><Lock :size="12" aria-hidden="true" />Waiting for a lead of {{ project?.name ?? 'the project' }} ({{ leads.join(' or ') }}) to turn it on</span>
      </div>
    </template>
  </div>
</template>

<style scoped>
.draftcard { border: 1px solid color-mix(in srgb, var(--accent) 40%, var(--border)); background: color-mix(in srgb, var(--accent) 6%, transparent); border-radius: var(--radius-card); padding: 8px 12px; }
.pill { display: inline-flex; align-items: center; gap: 4px; padding: 0 7px; border-radius: 999px; font-size: 11.5px; font-weight: 500; line-height: 19px; }
.num { display: inline-grid; place-items: center; min-width: 17px; height: 17px; border-radius: 999px; font-size: 10.5px; font-weight: 600; color: var(--muted); background: color-mix(in srgb, var(--text) 8%, transparent); }
.pill.on { color: var(--running-text); background: color-mix(in srgb, var(--running) 14%, transparent); }
</style>
