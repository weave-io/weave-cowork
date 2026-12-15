<script setup lang="ts">
import { computed, ref } from 'vue'
import { useRouter } from 'vue-router'
import { PopoverContent, PopoverPortal, PopoverRoot, PopoverTrigger } from 'reka-ui'
import { ChevronRight } from 'lucide-vue-next'
import { store } from '../../../store'
import { TERMS, termLink, type TermId } from '../../../terms'

// A settled word, explained where it first appears (docs/design-system.md, Shared parts): the word with a dotted underline; a click, Enter or
// Space opens a small card with what it means and a link to where it is, when you may open it. The card is a dialog: focus moves into it, Escape
// closes it and goes back to the word.
const props = defineProps<{ term: TermId }>()
const router = useRouter()
const open = ref(false)
const t = computed(() => TERMS[props.term])
const link = computed(() => termLink(props.term, store.isAdmin))
function go() { open.value = false; if (link.value) router.push(link.value.path) }
</script>
<template>
  <PopoverRoot v-model:open="open">
    <PopoverTrigger as-child>
      <button type="button" class="term" :data-term="term"><slot>{{ t.title.toLowerCase() }}</slot></button>
    </PopoverTrigger>
    <PopoverPortal>
      <PopoverContent side="bottom" align="start" :side-offset="6" :collision-padding="12" class="term-card" :aria-label="t.title" data-testid="term-card">
        <b>{{ t.title }}</b>
        <p>{{ t.text }}</p>
        <button v-if="link" type="button" class="more" data-testid="term-link" @click="go">{{ link.label }}<ChevronRight :size="13" aria-hidden="true" /></button>
      </PopoverContent>
    </PopoverPortal>
  </PopoverRoot>
</template>
<style>
.term { display: inline; border: 0; background: none; padding: 0; margin: 0; color: inherit; font: inherit; line-height: inherit; text-align: inherit; cursor: help;
  text-decoration: underline dotted color-mix(in srgb, var(--accent-text) 70%, transparent); text-decoration-thickness: 1px; text-underline-offset: 3px; border-radius: 2px; }
.term:hover, .term[data-state=open] { color: var(--accent-text); }
.term-card { z-index: 60; width: 300px; max-width: calc(100vw - 24px); padding: 12px 14px; border-radius: var(--radius-card); background: var(--card-bg); color: var(--text);
  border: 1px solid var(--border-strong); box-shadow: var(--menu-shadow); font-size: 13px; line-height: 1.5; font-weight: 400; text-align: left; }
.term-card:focus { outline: none; }
.term-card b { display: block; font-size: 13.5px; font-weight: 600; margin-bottom: 3px; }
.term-card p { margin: 0; }
.term-card .more { display: inline-flex; align-items: center; gap: 2px; margin-top: 8px; border: 0; background: none; padding: 0; color: var(--accent-text); font-size: 12.5px; font-weight: 500; cursor: pointer; }
.term-card .more:hover { text-decoration: underline; }
</style>
