<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { RouterLink, useRoute, useRouter } from 'vue-router'
import { BookOpen, Menu } from 'lucide-vue-next'
import { projectById, store } from '../store'
import { isPhone, navOpen } from '../layout'
import { cardLine, holdsFrom, loadCards, loadTopics, pickTopic, topicLine, type CatalogueCard, type CatalogueTopic } from '../library'
import { threadPath } from '../threads'
import { Button } from '@/components/ui/button'
import { EmptyState } from '@/components/ui/empty-state'

// Library (docs/build/library.md, slice 3; the prototype mockups/cowork/library-catalogue.html, "The catalogue"): a project's catalogue as this
// person may see it. Its topics with how many cards each has, and a topic's cards: the thread each came from (a link to it), its facts, who
// drafted it, and "unconfirmed" until the librarian confirms it. Only cards whose every source this person sees; the server applies the rule.
const props = defineProps<{ projectId: number }>()
const route = useRoute(), router = useRouter()
const project = computed(() => projectById(props.projectId))
const topics = ref<CatalogueTopic[]>([]), on = ref(true), loaded = ref(false), error = ref<string | null>(null)
const cards = ref<CatalogueCard[]>([])
const topic = computed(() => pickTopic(topics.value, typeof route.query.topic === 'string' ? route.query.topic : null))

async function load() {
  try { const t = await loadTopics(props.projectId); topics.value = t.topics; on.value = t.on; error.value = null } catch (e) { error.value = e instanceof Error ? e.message : 'Try again.' }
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
                <ul class="m-0 mt-1 grid list-none gap-1 p-0">
                  <li v-for="f in c.facts" :key="f.id" class="flex min-w-0 gap-2 text-[13px] leading-[1.45]" data-testid="library-fact">
                    <span class="mt-[7px] size-1.5 shrink-0 rounded-full bg-accent" aria-hidden="true" />
                    <span class="min-w-0 break-words">{{ f.text }}<span v-if="holdsFrom(f)" class="ml-1.5 text-[12px] whitespace-nowrap text-muted tabular-nums">{{ holdsFrom(f) }}</span></span>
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
.kind-thread { background: color-mix(in srgb, var(--complete) 18%, transparent); color: var(--complete-text); }
</style>
