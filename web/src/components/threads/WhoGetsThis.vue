<script setup lang="ts">
import { computed } from 'vue'
import { MessageSquare, Users } from 'lucide-vue-next'
import { channelMembers, store } from '../../store'
import type { ThreadState } from '../../types'
import { personWithAgent, whoGets } from './whoGets'

// Under a thread's reply box: who gets what's being typed (agents answer only when mentioned). "Only people get this. Give it to @fixer", each of
// the thread's agents a name to press, which puts its mention first; or "fixer gets this, and is told 3 replies are new in the thread." Nothing in a
// direct message with one agent, where every message is for it, or in a thread with no agent and none mentioned.
const props = defineProps<{ thread: ThreadState; text: string }>()
const emit = defineEmits<{ give: [handle: string] }>()
const members = computed(() => channelMembers(store.channels.find(c => c.id === props.thread.root.channelId) ?? null))
const direct = computed(() => store.channels.find(c => c.id === props.thread.root.channelId)?.kind === 'direct' && personWithAgent(members.value))
const gets = computed(() => whoGets(props.text, props.thread.agents, members.value.filter(m => m.kind === 'agent'), props.thread.replies))
</script>
<template>
  <div v-if="!direct && (gets.agents.length || thread.agents.length)" class="flex min-h-[31px] flex-wrap items-center gap-x-[7px] gap-y-1 px-2 pt-[7px] text-[12.5px] text-muted" aria-live="polite" data-testid="who-gets-this">
    <template v-if="gets.agents.length">
      <MessageSquare :size="12" class="shrink-0 text-accent-text" aria-hidden="true" />
      <span class="min-w-0 flex-1"><template v-for="(name, i) in gets.agents" :key="name">{{ i === 0 ? '' : i === gets.agents.length - 1 ? ' and ' : ', ' }}<b class="font-medium text-text">{{ name }}</b></template>{{ ' ' + gets.says }}</span>
    </template>
    <template v-else>
      <Users :size="12" class="shrink-0" aria-hidden="true" /><span>Only people get this. Give it to</span>
      <button v-for="a in thread.agents" :key="a.id" type="button" class="h-6 cursor-pointer rounded-full border border-border-strong bg-transparent px-[9px] text-[12.5px] font-medium text-accent-text transition-colors hover:bg-accent-dim"
        :aria-label="`Give it to ${a.handle}`" :data-give="a.handle" @mousedown.prevent @click="emit('give', a.handle)">@{{ a.handle }}</button>
    </template>
  </div>
</template>
