<script setup lang="ts">
import { computed, reactive, ref, watch } from 'vue'
import { RouterLink, useRoute, useRouter } from 'vue-router'
import { BookOpen, CircleX, Clock, Menu, Trash2, Undo2, X } from 'lucide-vue-next'
import { projectById, store } from '../store'
import { isPhone, navOpen } from '../layout'
import {
  cardLine, correction, correctionProblem, editOf, holdsFrom, loadCards, loadTopics, pickTopic, saveCorrection, topicLine, withdrawnLine,
  type CardEdit, type CatalogueCard, type CatalogueTopic, type CatalogueWithdrawal,
} from '../library'
import { threadPath } from '../threads'
import { Button } from '@/components/ui/button'
import { EmptyState } from '@/components/ui/empty-state'
import { ErrorNote } from '@/components/ui/error-note'
import { Input } from '@/components/ui/input'
import { Textarea } from '@/components/ui/textarea'

// Library (docs/build/library.md, slice 3; the prototype mockups/cowork/library-catalogue.html, "The catalogue"): a project's catalogue as this
// person may see it. Its topics with how many cards each has, and a topic's cards: the thread each came from (a link to it), its facts, who
// drafted it, and "unconfirmed" until the librarian confirms it. Only cards whose every source this person sees; the server applies the rule.
// Slice 6: a banner for each card withdrawn in the last week because a source went away (the prototype's step 10), a fact nobody has confirmed in
// six months marked possibly out of date, and Correct: a person who sees every source changes a fact's words or date, or takes a fact or a topic
// off the card, which then says who corrected it.
const props = defineProps<{ projectId: number }>()
const route = useRoute(), router = useRouter()
const project = computed(() => projectById(props.projectId))
const topics = ref<CatalogueTopic[]>([]), on = ref(true), loaded = ref(false), error = ref<string | null>(null)
const withdrawn = ref<CatalogueWithdrawal[]>([])
const cards = ref<CatalogueCard[]>([])
const topic = computed(() => pickTopic(topics.value, typeof route.query.topic === 'string' ? route.query.topic : null))

async function load() {
  try { const t = await loadTopics(props.projectId); topics.value = t.topics; on.value = t.on; withdrawn.value = t.withdrawn ?? []; error.value = null } catch (e) { error.value = e instanceof Error ? e.message : 'Try again.' }
  loaded.value = true
}
async function loadTopicCards() {
  if (!topic.value) { cards.value = []; return }
  try { cards.value = (await loadCards(props.projectId, topic.value)).cards } catch (e) { cards.value = []; error.value = e instanceof Error ? e.message : 'Try again.' }
}
watch(() => props.projectId, load, { immediate: true })
watch(topic, loadTopicCards, { immediate: true })
watch(() => store.viewsVersion, async () => { await load(); await loadTopicCards() })      // a card was drafted: the catalogue moved

function open(name: string) { if (name !== topic.value) router.replace({ query: { ...route.query, topic: name } }) }
const others = (c: CatalogueCard) => c.topics.filter(t => t.toLowerCase() !== topic.value?.toLowerCase())

// Correct: one card at a time
const editing = ref<string | null>(null), edit = reactive<CardEdit>({ facts: [], removeTopics: [] })
const saving = ref(false), saveError = ref<string | null>(null)
function startCorrecting(c: CatalogueCard) { Object.assign(edit, editOf(c)); editing.value = c.id; saveError.value = null }
function stopCorrecting() { editing.value = null; saveError.value = null }
const topicRemoved = (t: string) => edit.removeTopics.some(x => x.toLowerCase() === t.toLowerCase())
function toggleTopic(t: string) { edit.removeTopics = topicRemoved(t) ? edit.removeTopics.filter(x => x.toLowerCase() !== t.toLowerCase()) : [...edit.removeTopics, t] }
async function save(c: CatalogueCard) {
  const body = correction(c, edit)
  if (!body) { stopCorrecting(); return }
  saving.value = true; saveError.value = null
  try { await saveCorrection(props.projectId, c.id, body); stopCorrecting(); await load(); await loadTopicCards() }
  catch (e) { saveError.value = e instanceof Error ? e.message : 'Try again.' }
  finally { saving.value = false }
}
</script>
<template>
  <main class="flex min-h-0 min-w-0 flex-1 flex-col" data-testid="library-view">
    <header class="flex h-12 shrink-0 items-center gap-2.5 border-b border-border px-3 sm:px-4">
      <Button v-if="isPhone" variant="toolbar-icon" size="toolbar-lg" aria-label="Open menu" data-testid="phone-menu" @click="navOpen = true"><Menu :size="18" /></Button>
      <h2 class="m-0 flex items-center gap-1.5 text-[14px] font-medium whitespace-nowrap"><BookOpen :size="16" class="text-muted" aria-hidden="true" />Library</h2>
      <span class="truncate text-[13px] text-muted" data-testid="library-project">{{ project?.name }} · catalogue</span>
    </header>
    <div class="flex min-h-0 flex-1">
      <nav v-if="!isPhone && topics.length" class="thin-scrollbar w-[210px] shrink-0 overflow-auto border-r border-border px-2 py-2.5" aria-label="Topics" data-testid="library-topics">
        <div class="px-2 pt-2 pb-1 text-[12px] font-medium text-muted">Topics in {{ project?.name }}</div>
        <button v-for="t in topics" :key="t.name" type="button" class="topic-row" :class="{ active: t.name === topic }" :aria-current="t.name === topic ? 'page' : undefined"
          :data-topic="t.name" data-testid="library-topic" @click="open(t.name)">
          <span class="truncate">{{ t.name }}</span><span class="ml-auto pl-2 text-[11.5px] text-muted tabular-nums">{{ t.cards }}</span>
        </button>
      </nav>
      <div class="thin-scrollbar min-h-0 min-w-0 flex-1 overflow-auto">
        <div class="mx-auto max-w-[820px] px-3 pt-3 pb-8 sm:px-6 sm:pt-[18px]">
          <div v-if="isPhone && topics.length" class="thin-scrollbar mb-3 flex gap-0.5 overflow-x-auto border-b border-border" role="tablist" aria-label="Topics" data-testid="library-topics">
            <button v-for="t in topics" :key="t.name" type="button" role="tab" :aria-selected="t.name === topic" :data-topic="t.name" data-testid="library-topic"
              class="-mb-px inline-flex shrink-0 cursor-pointer items-center gap-1.5 border-0 border-b-2 bg-transparent px-2.5 py-2 text-[13px] whitespace-nowrap"
              :class="t.name === topic ? 'border-accent font-medium text-text' : 'border-transparent text-muted'" @click="open(t.name)">
              {{ t.name }}<span class="rounded-full bg-text/8 px-1.5 text-[11px]">{{ t.cards }}</span>
            </button>
          </div>

          <p v-if="loaded && !on" class="mb-3 rounded-card border border-border bg-card-bg px-3 py-2 text-[13px] text-muted" data-testid="library-off">
            {{ project?.name }}'s library is off: nothing new is filed. A lead turns it on in Project settings › Library.
          </p>
          <p v-if="error" class="text-[13px] text-error-text" data-testid="library-error">{{ error }}</p>
          <EmptyState v-if="loaded && !error && !topics.length" :icon="BookOpen" title="Nothing filed yet"
            :description="`When an agent resolves a thread in ${project?.name ?? 'this project'} with a card, its topics and facts show here.`" />

          <div v-for="w in withdrawn" :key="w.cardId" class="withdrawn mb-3 flex items-start gap-2.5 rounded-card border px-3.5 py-2.5 text-[13.5px] leading-[1.45]" role="status" data-testid="library-withdrawn">
            <CircleX :size="16" class="mt-0.5 shrink-0 text-idle-text" aria-hidden="true" />
            <span class="min-w-0">{{ withdrawnLine(w).before }} <RouterLink :to="threadPath(w.channelId, w.threadId)" class="font-semibold text-text hover:underline">{{ w.title }}</RouterLink> {{ withdrawnLine(w).after }}</span>
          </div>

          <template v-if="topic">
            <h3 class="m-0 text-[20px] font-semibold tracking-[-0.01em]" data-testid="library-topic-title">{{ topic }}</h3>
            <p class="m-0 mb-3.5 text-[13px] text-muted" data-testid="library-topic-line">{{ topicLine(cards) }}</p>
            <div class="mb-1 text-[12px] font-medium text-muted">Cards</div>
            <article v-for="c in cards" :key="c.id" class="flex items-start gap-2.5 border-b border-border px-0.5 py-3 last:border-b-0" data-testid="library-card" :data-card="c.id">
              <span class="kind-thread grid size-5 shrink-0 place-items-center rounded-[5px] text-[9.5px] font-bold" aria-hidden="true">T</span>
              <div class="grid min-w-0 flex-1 gap-1">
                <div class="flex min-w-0 flex-wrap items-center gap-x-2 gap-y-1">
                  <RouterLink :to="threadPath(c.source.channelId, c.source.threadId)" class="min-w-0 truncate text-[13.5px] font-medium text-text hover:underline" data-testid="library-card-source">{{ c.source.title }}</RouterLink>
                  <span v-if="!c.confirmed" class="status-pill waiting" data-testid="library-card-unconfirmed">unconfirmed</span>
                </div>
                <div class="text-[12px] text-muted" data-testid="library-card-line">{{ cardLine(c) }}</div>

                <form v-if="editing === c.id" class="mt-1.5 grid gap-2.5" data-testid="library-correct-form" @submit.prevent="save(c)">
                  <div v-for="(f, i) in edit.facts" :key="f.id" class="grid gap-1.5" :class="{ 'opacity-55': f.remove }" data-testid="library-correct-fact">
                    <div class="flex items-start gap-1.5">
                      <Textarea :model-value="f.text" :disabled="f.remove" class="min-h-0 flex-1 resize-none text-[13px]" rows="2" :aria-label="`Fact ${i + 1}`"
                        data-testid="library-correct-text" @update:model-value="v => (f.text = String(v))" />
                      <Button type="button" variant="toolbar-icon" size="toolbar-lg" :aria-label="f.remove ? `Keep fact ${i + 1}` : `Remove fact ${i + 1}`"
                        :title="f.remove ? 'Keep it' : 'Take it off the card'" data-testid="library-correct-remove" @click="f.remove = !f.remove">
                        <Undo2 v-if="f.remove" :size="15" /><Trash2 v-else :size="15" />
                      </Button>
                    </div>
                    <label v-if="!f.remove" class="flex items-center gap-2 text-[12px] text-muted">Holds from
                      <Input :model-value="f.holdsFrom" type="date" class="h-8 w-[160px] text-[12.5px]" data-testid="library-correct-date" @update:model-value="v => (f.holdsFrom = String(v))" />
                    </label>
                  </div>
                  <div class="flex flex-wrap items-center gap-1.5">
                    <span class="text-[12px] text-muted">Topics</span>
                    <button v-for="t in c.topics" :key="t" type="button" class="topic-chip" :class="{ removed: topicRemoved(t) }" :aria-pressed="topicRemoved(t)"
                      :aria-label="topicRemoved(t) ? `Keep the topic ${t}` : `Take the topic ${t} off`" data-testid="library-correct-topic" @click="toggleTopic(t)">
                      {{ t }}<Undo2 v-if="topicRemoved(t)" :size="12" aria-hidden="true" /><X v-else :size="12" aria-hidden="true" />
                    </button>
                  </div>
                  <p v-if="correctionProblem(c, edit)" class="m-0 text-[12px] text-muted" data-testid="library-correct-problem">{{ correctionProblem(c, edit) }}</p>
                  <ErrorNote v-if="saveError" compact message="Couldn't correct the card." :reason="saveError" />
                  <div class="flex gap-2">
                    <Button type="submit" size="sm" :disabled="saving || !!correctionProblem(c, edit)" data-testid="library-correct-save">Save</Button>
                    <Button type="button" variant="ghost" size="sm" :disabled="saving" data-testid="library-correct-cancel" @click="stopCorrecting">Cancel</Button>
                  </div>
                </form>

                <template v-else>
                  <ul class="m-0 mt-1 grid list-none gap-1 p-0">
                    <li v-for="f in c.facts" :key="f.id" class="flex min-w-0 gap-2 text-[13px] leading-[1.45]" data-testid="library-fact">
                      <span class="mt-[7px] size-1.5 shrink-0 rounded-full" :class="f.flagged ? 'bg-idle' : 'bg-accent'" aria-hidden="true" />
                      <span class="min-w-0 break-words">{{ f.text }}<span v-if="holdsFrom(f)" class="ml-1.5 text-[12px] whitespace-nowrap text-muted tabular-nums">{{ holdsFrom(f) }}</span><span
                        v-if="f.flagged" class="ml-1.5 inline-flex items-center gap-1 align-[1px] text-[12px] whitespace-nowrap text-idle-text" title="Nobody has confirmed it in six months"
                        data-testid="library-fact-flagged"><Clock :size="12" aria-hidden="true" />possibly out of date</span></span>
                    </li>
                  </ul>
                  <div v-if="others(c).length" class="mt-0.5 flex flex-wrap gap-1">
                    <button v-for="t in others(c)" :key="t" type="button" class="cursor-pointer rounded-full border-0 bg-accent-dim px-2 text-[11.5px] leading-[18px] text-accent-text hover:underline"
                      data-testid="library-card-topic" @click="open(t)">{{ t }}</button>
                  </div>
                </template>
              </div>
              <Button v-if="c.canCorrect && editing !== c.id" variant="outline" size="sm" class="h-7 shrink-0 px-2.5 text-[12.5px]" data-testid="library-correct" @click="startCorrecting(c)">Correct</Button>
            </article>
          </template>
        </div>
      </div>
    </div>
  </main>
</template>
<style scoped>
.topic-row { width: 100%; min-width: 0; min-height: 32px; display: flex; align-items: center; padding: 0 8px; margin: 1px 0; border: 0; border-radius: var(--radius-btn); background: transparent;
  color: var(--muted); text-align: left; cursor: pointer; font-size: 13px; transition: background var(--transition), color var(--transition); }
.topic-row:hover { background: color-mix(in srgb, var(--text) 5%, transparent); color: var(--text); }
.topic-row.active { background: color-mix(in srgb, var(--text) 8%, transparent); color: var(--text); font-weight: 500; }
.withdrawn { background: color-mix(in srgb, var(--idle) 8%, var(--main-bg)); border-color: color-mix(in srgb, var(--idle) 40%, transparent); }
.topic-chip { display: inline-flex; align-items: center; gap: 3px; border: 0; border-radius: 999px; padding: 0 6px 0 8px; font-size: 11.5px; line-height: 20px; cursor: pointer;
  background: var(--accent-dim); color: var(--accent-text); }
.topic-chip.removed { background: color-mix(in srgb, var(--text) 7%, transparent); color: var(--muted); text-decoration: line-through; }
.kind-thread { background: color-mix(in srgb, var(--complete) 18%, transparent); color: var(--complete-text); }
</style>
