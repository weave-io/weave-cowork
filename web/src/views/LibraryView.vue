<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { RouterLink, useRoute, useRouter } from 'vue-router'
import { BookOpen, Clock, Menu } from 'lucide-vue-next'
import { projectById, store } from '../store'
import { isPhone, navOpen } from '../layout'
import {
  cardLine, day, factLine, holdsFrom, kindLetter, loadCards, loadFiling, loadTopicFacts, loadTopics, pickTopic, queueAction, queueLine, queueTitle, timeline,
  roundLine, roundTitle, topicChangeLine, topicLine, type CatalogueCard, type CatalogueTopic, type FilingView, type TopicFactsView,
} from '../library'
import { threadPath } from '../threads'
import { Button } from '@/components/ui/button'
import { EmptyState } from '@/components/ui/empty-state'

// Library (docs/build/library.md, slices 3 to 5; the prototype mockups/cowork/library-catalogue.html, "The catalogue"): a project's catalogue as
// this person may see it. Its topics with how many cards each has; a topic's facts, latest first, with what each replaced struck through below
// it; and its cards: the source each came from (a link to its thread), its facts, who drafted or filed it, and "unconfirmed" until the librarian
// confirms it. The Filing tab: what waits in the filing queue, and for leads each topic change. Only cards and sources this person sees; the
// server applies the rule.
const props = defineProps<{ projectId: number }>()
const route = useRoute(), router = useRouter()
const project = computed(() => projectById(props.projectId))
const tab = computed<'catalogue' | 'filing'>(() => (route.query.tab === 'filing' ? 'filing' : 'catalogue'))
const topics = ref<CatalogueTopic[]>([]), on = ref(true), loaded = ref(false), error = ref<string | null>(null)
const cards = ref<CatalogueCard[]>([])
const facts = ref<TopicFactsView | null>(null)
const filing = ref<FilingView | null>(null)
const topic = computed(() => pickTopic(topics.value, typeof route.query.topic === 'string' ? route.query.topic : null))
const lines = computed(() => (facts.value ? timeline(facts.value) : []))

async function load() {
  try {
    const [t, f] = await Promise.all([loadTopics(props.projectId), loadFiling(props.projectId)])
    topics.value = t.topics; on.value = t.on; filing.value = f; error.value = null
  } catch (e) { error.value = e instanceof Error ? e.message : 'Try again.' }
  loaded.value = true
}
async function loadTopic() {
  if (!topic.value) { cards.value = []; facts.value = null; return }
  try {
    const [c, f] = await Promise.all([loadCards(props.projectId, topic.value), loadTopicFacts(props.projectId, topic.value)])
    cards.value = c.cards; facts.value = f
  } catch (e) { cards.value = []; facts.value = null; error.value = e instanceof Error ? e.message : 'Try again.' }
}
watch(() => props.projectId, load, { immediate: true })
watch(topic, loadTopic, { immediate: true })
watch(() => store.viewsVersion, async () => { await load(); await loadTopic() })      // a card was filed or a source waits: the catalogue moved

function open(name: string) { if (name !== topic.value) router.replace({ query: { ...route.query, topic: name } }) }
function show(t: 'catalogue' | 'filing') { if (t !== tab.value) router.replace({ query: { ...route.query, tab: t === 'filing' ? 'filing' : undefined } }) }
const others = (c: CatalogueCard) => c.topics.filter(t => t.toLowerCase() !== topic.value?.toLowerCase())
const waiting = computed(() => filing.value?.waiting.length ?? 0)
const allReplaced = (c: CatalogueCard) => c.facts.length > 0 && c.facts.every(f => f.replacedBy)
</script>
<template>
  <main class="flex min-h-0 min-w-0 flex-1 flex-col" data-testid="library-view">
    <header class="flex h-12 shrink-0 items-center gap-2.5 border-b border-border px-3 sm:px-4">
      <Button v-if="isPhone" variant="toolbar-icon" size="toolbar-lg" aria-label="Open menu" data-testid="phone-menu" @click="navOpen = true"><Menu :size="18" /></Button>
      <h2 class="m-0 flex items-center gap-1.5 text-[14px] font-medium whitespace-nowrap"><BookOpen :size="16" class="text-muted" aria-hidden="true" />Library</h2>
      <span class="min-w-0 truncate text-[13px] text-muted" data-testid="library-project">{{ project?.name }}<span v-if="!isPhone"> · {{ tab === 'filing' ? 'filing' : 'catalogue' }}</span></span>
      <div class="ml-auto flex shrink-0 gap-0.5" role="tablist" aria-label="Library">
        <button type="button" role="tab" class="lib-tab" :aria-selected="tab === 'catalogue'" data-testid="library-tab" data-tab="catalogue" @click="show('catalogue')">Catalogue</button>
        <button type="button" role="tab" class="lib-tab" :aria-selected="tab === 'filing'" data-testid="library-tab" data-tab="filing" @click="show('filing')">
          <Clock :size="13" aria-hidden="true" />Filing<span v-if="waiting" class="rounded-full bg-text/8 px-1.5 text-[11px] tabular-nums" data-testid="library-waiting-count">{{ waiting }}</span>
        </button>
      </div>
    </header>

    <!-- the Filing tab: what waits in the queue, each line only to someone who sees its source; topic changes for leads -->
    <div v-if="tab === 'filing'" class="thin-scrollbar min-h-0 flex-1 overflow-auto" data-testid="library-filing">
      <div class="mx-auto max-w-[820px] px-3 pt-3 pb-8 sm:px-6 sm:pt-[18px]">
        <h3 class="m-0 text-[20px] font-semibold tracking-[-0.01em]">Filing</h3>
        <p class="m-0 mb-3.5 text-[13px] text-muted" data-testid="library-filing-line">
          <template v-if="filing?.librarian">Kept by {{ filing.librarian }}: it confirms what agents drafted, files the rest and skips what has nothing lasting.</template>
          <template v-else>Nobody holds the librarian role: a lead gives it in Project settings › Library.</template>
        </p>
        <p v-if="loaded && !on" class="mb-3 rounded-card border border-border bg-card-bg px-3 py-2 text-[13px] text-muted">
          {{ project?.name }}'s library is off: nothing new is filed. A lead turns it on in Project settings › Library.
        </p>
        <p v-if="error" class="text-[13px] text-error-text" data-testid="library-error">{{ error }}</p>
        <div class="mb-1 text-[12px] font-medium text-muted">Waiting, oldest first</div>
        <EmptyState v-if="loaded && !error && !waiting" :icon="Clock" title="Nothing waits to be filed"
          description="When a thread is resolved or archived, a document version is named or an artifact is shown, it waits here until the librarian files it." />
        <article v-for="q in filing?.waiting ?? []" :key="q.source" class="flex items-start gap-2.5 border-b border-border px-0.5 py-3 last:border-b-0"
          data-testid="library-queued" :data-source="q.source">
          <span class="kind grid size-5 shrink-0 place-items-center rounded-[5px] text-[9.5px] font-bold" :class="`kind-${q.kind}`" aria-hidden="true">{{ kindLetter(q) }}</span>
          <div class="grid min-w-0 flex-1 gap-1">
            <div class="flex min-w-0 items-center gap-x-2">
              <RouterLink :to="threadPath(q.channelId, q.threadId)" class="min-w-0 truncate text-[13.5px] font-medium text-text hover:underline" data-testid="library-queued-source">{{ queueTitle(q) }}</RouterLink>
              <span class="status-pill shrink-0" :class="q.cardId ? 'working' : 'waiting'" data-testid="library-queued-action">{{ queueAction(q) }}</span>
            </div>
            <div class="text-[12px] text-muted" data-testid="library-queued-line">{{ queueLine(q) }}</div>
          </div>
        </article>

        <template v-if="filing?.rounds?.length">
          <div class="mt-6 mb-1 text-[12px] font-medium text-muted">Filing rounds</div>
          <p class="m-0 mb-1 text-[12px] text-muted">Every hour while anything waits: one for {{ project?.name }}'s public channels, and one in each private channel the librarian is in.</p>
          <article v-for="r in filing.rounds" :key="r.threadId" class="flex items-start gap-2.5 border-b border-border px-0.5 py-2.5 last:border-b-0" data-testid="library-round" :data-thread="r.threadId">
            <Clock :size="16" class="mt-0.5 shrink-0 text-muted" aria-hidden="true" />
            <div class="grid min-w-0 flex-1 gap-0.5">
              <div class="flex min-w-0 items-center gap-x-2">
                <RouterLink :to="threadPath(r.channelId, r.threadId)" class="min-w-0 truncate text-[13.5px] font-medium text-text hover:underline" data-testid="library-round-thread">{{ roundTitle(r, project?.name ?? 'The project') }}</RouterLink>
                <span class="status-pill shrink-0" :class="r.endedAt == null ? 'working' : 'done'">{{ r.endedAt == null ? 'going' : 'done' }}</span>
              </div>
              <div class="text-[12px] text-muted" data-testid="library-round-line">{{ roundLine(r) }}</div>
            </div>
          </article>
        </template>

        <template v-if="filing?.topicChanges">
          <div class="mt-6 mb-1 text-[12px] font-medium text-muted">Topic changes</div>
          <p v-if="!filing.topicChanges.length" class="m-0 text-[13px] text-muted">The librarian hasn't changed {{ project?.name }}'s topics yet.</p>
          <div v-for="c in filing.topicChanges" :key="c.at + c.kind + c.topics.join()" class="flex min-w-0 items-baseline gap-2 border-b border-border py-2 text-[13px] last:border-b-0" data-testid="library-topic-change">
            <span class="min-w-0 flex-1 break-words">{{ topicChangeLine(c) }}</span>
            <span class="shrink-0 text-[12px] text-muted tabular-nums">{{ c.by ?? 'the librarian' }} · {{ day(new Date(c.at)) }}</span>
          </div>
        </template>
      </div>
    </div>

    <div v-else class="flex min-h-0 flex-1">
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
            :description="`When an agent resolves a thread in ${project?.name ?? 'this project'} with a card, or the librarian files one, its topics and facts show here.`" />

          <template v-if="topic">
            <h3 class="m-0 text-[20px] font-semibold tracking-[-0.01em]" data-testid="library-topic-title">{{ topic }}</h3>
            <p class="m-0 mb-3.5 text-[13px] text-muted" data-testid="library-topic-line">{{ topicLine(cards) }}</p>

            <template v-if="lines.length">
              <div class="mb-1 text-[12px] font-medium text-muted">Latest, newest first</div>
              <ol class="m-0 mb-5 grid list-none p-0" data-testid="library-latest">
                <li v-for="l in lines" :key="l.fact.id" class="tl-item" :class="{ old: l.replaced }" :style="{ '--depth': l.depth }" data-testid="library-latest-fact"
                  :data-fact="l.fact.id" :data-replaced="l.replaced || undefined">
                  <span class="text-right text-[12px] text-muted tabular-nums">{{ day(new Date(l.fact.card.sourceAt)) }}</span>
                  <span class="tl-dot" aria-hidden="true" />
                  <div class="min-w-0">
                    <div class="what break-words text-[13.5px]">{{ l.fact.text }}<span v-if="holdsFrom(l.fact)" class="ml-1.5 text-[12px] whitespace-nowrap text-muted tabular-nums">{{ holdsFrom(l.fact) }}</span></div>
                    <div class="text-[12px] text-muted" data-testid="library-latest-from">
                      <RouterLink :to="threadPath(l.fact.card.source.channelId, l.fact.card.source.threadId)" class="from-link hover:underline">{{ factLine(l) }}</RouterLink>
                    </div>
                  </div>
                </li>
              </ol>
            </template>

            <div class="mb-1 text-[12px] font-medium text-muted">Cards</div>
            <article v-for="c in cards" :key="c.id" class="flex items-start gap-2.5 border-b border-border px-0.5 py-3 last:border-b-0" data-testid="library-card" :data-card="c.id">
              <span class="kind grid size-5 shrink-0 place-items-center rounded-[5px] text-[9.5px] font-bold" :class="`kind-${c.source.kind}`" aria-hidden="true">{{ kindLetter(c.source) }}</span>
              <div class="grid min-w-0 flex-1 gap-1">
                <div class="flex min-w-0 flex-wrap items-center gap-x-2 gap-y-1">
                  <RouterLink :to="threadPath(c.source.channelId, c.source.threadId)" class="min-w-0 truncate text-[13.5px] font-medium text-text hover:underline" data-testid="library-card-source">{{ c.source.title }}</RouterLink>
                  <span v-if="!c.confirmed" class="status-pill waiting" data-testid="library-card-unconfirmed">unconfirmed</span>
                  <span v-else class="status-pill done" data-testid="library-card-confirmed">confirmed</span>
                  <span v-if="allReplaced(c)" class="status-pill archived">replaced</span>
                </div>
                <div class="text-[12px] text-muted" data-testid="library-card-line">{{ cardLine(c) }}</div>
                <ul class="m-0 mt-1 grid list-none gap-1 p-0">
                  <li v-for="f in c.facts" :key="f.id" class="flex min-w-0 gap-2 text-[13px] leading-[1.45]" :class="{ 'text-muted': f.replacedBy }" data-testid="library-fact">
                    <span class="mt-[7px] size-1.5 shrink-0 rounded-full" :class="f.replacedBy ? 'bg-muted' : 'bg-accent'" aria-hidden="true" />
                    <span class="min-w-0 break-words"><span :class="{ 'line-through': f.replacedBy }">{{ f.text }}</span><span v-if="holdsFrom(f)" class="ml-1.5 text-[12px] whitespace-nowrap text-muted tabular-nums">{{ holdsFrom(f) }}</span><span
                      v-if="f.replacedAt" class="ml-1.5 text-[12px] whitespace-nowrap text-muted">replaced on {{ day(new Date(f.replacedAt)) }}</span></span>
                  </li>
                </ul>
                <div v-if="others(c).length" class="mt-0.5 flex flex-wrap gap-1">
                  <button v-for="t in others(c)" :key="t" type="button" class="cursor-pointer rounded-full border-0 bg-accent-dim px-2 text-[11.5px] leading-[18px] text-accent-text hover:underline"
                    data-testid="library-card-topic" @click="open(t)">{{ t }}</button>
                </div>
              </div>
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
.lib-tab { display: inline-flex; align-items: center; gap: 5px; min-height: 30px; padding: 0 10px; border: 0; border-radius: var(--radius-btn); background: transparent; color: var(--muted);
  font-size: 13px; cursor: pointer; transition: background var(--transition), color var(--transition); }
.lib-tab:hover { background: color-mix(in srgb, var(--text) 5%, transparent); color: var(--text); }
.lib-tab[aria-selected='true'] { background: color-mix(in srgb, var(--text) 8%, transparent); color: var(--text); font-weight: 500; }
.kind-thread { background: color-mix(in srgb, var(--complete) 18%, transparent); color: var(--complete-text); }
.kind-document { background: color-mix(in srgb, var(--running) 18%, transparent); color: var(--running-text); }
.kind-artifact { background: color-mix(in srgb, var(--queued) 18%, transparent); color: var(--queued-text); }
/* the timeline, as the prototype's "Latest, newest first": a date, a dot, the fact; a replaced fact struck through under what replaced it */
.tl-item { display: grid; grid-template-columns: 64px 12px 1fr; gap: 10px; align-items: start; padding: 6px 0 6px calc(var(--depth, 0) * 22px); }
.tl-dot { width: 10px; height: 10px; border-radius: 50%; margin-top: 5px; background: var(--accent); box-shadow: 0 0 0 3px var(--accent-dim); }
.tl-item.old .tl-dot { background: var(--muted); box-shadow: none; }
.tl-item.old .what { color: var(--muted); text-decoration: line-through; }
.from-link { color: var(--muted); }      /* app.css colours every link; a fact's source stays quiet, as the prototype's "from …" line */
@media (max-width: 640px) { .tl-item { grid-template-columns: 50px 10px 1fr; gap: 8px; padding-left: calc(var(--depth, 0) * 14px); } }
</style>
