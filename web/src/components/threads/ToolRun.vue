<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { ChevronRight, X, FileText, Pencil, Search, Terminal, Wrench, Globe, Trash2, Brain } from 'lucide-vue-next'
import type { Component } from 'vue'
import type { Post } from '../../types'
import { isRunning, summary, ticker, took } from './turn'

// A run of an agent's tool calls in a thread (the refresh's live line). While the agent works on it: quiet rows that pulse once as they
// arrive, under one line with a breathing glyph, what it's doing now and the seconds so far. Once it's done: one line that says what it did
// and opens to show the rows. The rows stay in the page either way, so a reload or a search finds them.
const props = defineProps<{ posts: Post[]; live: boolean; until: number | null }>()
const open = ref(false)
const icons: Record<string, Component> = { read: FileText, edit: Pencil, search: Search, execute: Terminal, fetch: Globe, delete: Trash2, think: Brain }
const icon = (p: Post) => icons[p.meta?.toolKind] ?? Wrench
const label = (p: Post) => !p.meta?.toolKind || p.meta.toolKind === 'other' ? 'tool' : p.meta.toolKind
// rows already there when the run is drawn came from history: only the ones that arrive afterwards pulse, and only while it's live (a
// folded run opened later doesn't replay it)
const seen = new Set(props.posts.map(p => p.id))
const arrived = (p: Post) => !seen.has(p.id)

const now = ref(Date.now())
let timer: ReturnType<typeof setInterval> | null = null
const tick = (on: boolean) => {
  if (on && !timer) timer = setInterval(() => { now.value = Date.now() }, 1000)
  if (!on && timer) { clearInterval(timer); timer = null }
}
onMounted(() => tick(props.live))
watch(() => props.live, tick)
onBeforeUnmount(() => tick(false))

const doing = computed(() => ticker(props.posts))
const done = computed(() => `${summary(props.posts)}${props.until ? ` · ${took(props.posts, props.until)}` : ''}`)
const failed = computed(() => props.posts.some(p => p.meta?.status === 'failed'))
</script>
<template>
  <div class="my-0.5 ml-[54px] text-[13px] text-muted" data-testid="tool-run" :data-live="live ? 'true' : 'false'">
    <button v-if="!live" type="button" class="flex max-w-full cursor-pointer items-center gap-1.5 rounded-[6px] border-0 bg-transparent py-0.5 pr-1.5 pl-0 text-left text-muted transition-colors hover:text-text"
      :aria-expanded="open" data-testid="tool-run-summary" @click="open = !open">
      <ChevronRight :size="14" class="shrink-0 transition-transform" :class="open && 'rotate-90'" aria-hidden="true" />
      <span class="min-w-0 truncate" :class="failed && 'text-error-text'">{{ done }}</span>
    </button>
    <div v-show="live || open" class="mt-0.5 mb-1 ml-[6px] border-l border-border pl-3.5">
      <div v-for="p in posts" :key="p.id" class="tool-row flex items-center gap-2 rounded-[6px] px-1.5 -mx-1.5 leading-6" :class="live && arrived(p) && 'arrive'"
        data-testid="tool-row" :data-status="p.meta?.status">
        <component :is="icon(p)" :size="13" class="shrink-0" aria-hidden="true" />
        <span v-if="label(p) !== p.body.toLowerCase()" class="text-[12.5px] text-text/70">{{ label(p) }}</span>
        <span class="min-w-0 truncate font-mono text-[12px]">{{ p.body }}</span>
        <span v-if="p.meta?.status === 'failed'" class="ml-0.5 flex shrink-0 items-center gap-1 text-[12px] text-error-text"><X :size="13" aria-hidden="true" />failed</span>
        <span v-else-if="live && isRunning(p)" class="ml-0.5 size-1.5 shrink-0 rounded-full bg-running pulse" aria-label="Running" />
      </div>
    </div>
    <div v-if="live" class="flex items-center gap-2 py-0.5" data-testid="live-line">
      <span class="live-glyph" aria-hidden="true"><i /><i /><i /><i /></span>
      <span class="relative h-5 min-w-0 overflow-hidden"><span :key="doing" class="ticker block truncate">{{ doing }}</span></span>
      <span class="shrink-0 tabular-nums text-text/55">{{ took(posts, now) }}</span>
    </div>
  </div>
</template>
<style scoped>
@media (prefers-reduced-motion: no-preference) {
  .tool-row.arrive { animation: live-arrive 900ms ease-out; }
  .ticker { animation: live-roll 220ms cubic-bezier(.4, 0, .2, 1); }
}
@keyframes live-arrive { from { background: color-mix(in srgb, var(--text) 7%, transparent); } to { background: transparent; } }
@keyframes live-roll { from { transform: translateY(100%); opacity: 0; } to { transform: none; opacity: 1; } }
</style>
