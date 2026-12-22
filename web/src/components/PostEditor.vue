<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import type { Post } from '../types'
import { channelMembers, store } from '../store'
import { put } from '../api'
import { Button } from '@/components/ui/button'
import { mentionsIn, personWithAgent } from './threads/whoGets'

// Editing your own message in place (everyday conversation, slice 3). When agents were given it, "Tell … about the change" (on unless you
// untick it) gives them the new words as a reply marked as your edit, so they don't go on from the old ones.
const props = defineProps<{ post: Post }>()
const emit = defineEmits<{ done: [] }>()
const text = ref(props.post.body)
const tell = ref(true)
const error = ref('')
const saving = ref(false)
const el = ref<HTMLTextAreaElement | null>(null)
// the agents that were given this post: a thread's opening post knows its agents; of a reply, those of the thread on screen that it mentions (all
// of them in a direct message with one agent, where no mention is needed)
const channel = computed(() => store.channels.find(c => c.id === props.post.channelId) ?? null)
const toAll = computed(() => channel.value?.kind === 'direct' && personWithAgent(channelMembers(channel.value)))
const agents = computed(() => props.post.threadId == null ? (props.post.threadAgents ?? [])
  : store.feed.thread?.rootId === props.post.threadId ? store.feed.thread.agents.map(a => a.handle).filter(h => toAll.value || mentionsIn(props.post.body).has(h.toLowerCase())) : [])
const agentNames = computed(() => agents.value.length <= 1 ? agents.value.join('') : `${agents.value.slice(0, -1).join(', ')} and ${agents.value[agents.value.length - 1]}`)
onMounted(() => { el.value?.focus(); el.value?.setSelectionRange(text.value.length, text.value.length) })
async function save() {
  const body = text.value.trim()
  if (!body) { error.value = 'Write something first. To take a message back, delete it.'; return }
  if (body === props.post.body) { emit('done'); return }
  saving.value = true; error.value = ''
  try { Object.assign(props.post, await put(`/posts/${props.post.id}`, { body, tellAgents: agents.value.length ? tell.value : false })); emit('done') }
  catch (e: any) { error.value = e?.message ?? "Couldn't save. Try again." }
  finally { saving.value = false }
}
function onKey(e: KeyboardEvent) {
  if (e.key === 'Escape') { e.preventDefault(); emit('done') }
  else if (e.key === 'Enter' && !e.shiftKey && !e.isComposing) { e.preventDefault(); save() }
}
</script>
<template>
  <div class="mt-1 grid max-w-[640px] gap-2 rounded-card border border-border-strong bg-card-bg p-2.5" data-testid="post-editor">
    <textarea ref="el" v-model="text" rows="2" aria-label="Edit message" data-testid="post-editor-text"
      class="max-h-60 min-h-[44px] w-full resize-none rounded-btn border border-input bg-transparent px-2.5 py-1.5 text-sm text-text outline-none focus:border-accent/60" style="field-sizing: content" @keydown="onKey" />
    <label v-if="agents.length" class="flex cursor-pointer items-start gap-2 text-[13px]" data-testid="post-editor-tell">
      <input v-model="tell" type="checkbox" class="mt-[3px] accent-(--accent)" />
      <span>Tell {{ agentNames }} about the change<span class="block text-[12px] text-muted">{{ agents.length === 1 ? 'It gets' : 'They get' }} the new words as a reply, marked as your edit.</span></span>
    </label>
    <div v-if="error" class="text-[12.5px] text-error-text" data-testid="post-editor-error">{{ error }}</div>
    <div class="flex flex-wrap items-center gap-2">
      <Button size="sm" :disabled="saving" data-testid="post-editor-save" @click="save">Save</Button>
      <Button size="sm" variant="ghost" @click="emit('done')">Cancel</Button>
      <span class="text-[12px] text-muted">Enter to save · Esc to cancel</span>
    </div>
  </div>
</template>
