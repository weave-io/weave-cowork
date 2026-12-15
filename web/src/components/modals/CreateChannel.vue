<script setup lang="ts">
import { computed, ref } from 'vue'
import { useRouter } from 'vue-router'
import { Hash, Volume2, MessageCircleQuestion } from 'lucide-vue-next'
import { post, ApiError } from '../../api'
import { store, closeModal, loadBootstrap, projectById } from '../../store'
import FormField from '../FormField.vue'
import { Button } from '@/components/ui/button'
import { Switch } from '@/components/ui/switch'
import { ErrorNote } from '@/components/ui/error-note'
import { Spinner } from '@/components/ui/spinner'

const router = useRouter()
const projectId: number | null = store.modal?.props?.projectId ?? null
const project = projectById(projectId)
const name = ref(''), topic = ref(''), isPrivate = ref(false), kind = ref<'text' | 'voice' | 'forum'>('text'), error = ref(''), busy = ref(false)
// a forum (slice 11): its tags, and an agent that answers every new post first
const tags = ref(''), answeredBy = ref<number | null>(null)
const agents = computed(() => store.members.filter(m => m.kind === 'agent' && !m.removed))
async function create() {
  error.value = ''; busy.value = true
  try {
    const { id } = await post('/channels', { name: name.value, topic: topic.value, isPrivate: isPrivate.value, kind: kind.value, projectId,
      ...(kind.value === 'forum' ? { tags: tags.value.split(/[,\s]+/).filter(Boolean), answeredBy: answeredBy.value } : {}) })
    await loadBootstrap(); closeModal(); router.push(`/c/${id}`)
  } catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' } finally { busy.value = false }
}
</script>
<template>
  <form @submit.prevent="create">
    <p v-if="project" class="mt-0 mb-3 text-[13px] text-muted" data-testid="channel-in-project">In <b class="font-medium text-text">{{ project.name }}</b>: its members see it, and its agents take part.</p>
    <div class="mb-3 grid grid-cols-3 gap-2" role="radiogroup" aria-label="Channel type">
      <Button type="button" role="radio" :aria-checked="kind === 'text'" :variant="kind === 'text' ? 'secondary' : 'outline'" class="justify-start" :class="kind === 'text' && 'border border-accent'" data-testid="kind-text" @click="kind = 'text'"><Hash :size="16" />Text</Button>
      <Button type="button" role="radio" :aria-checked="kind === 'voice'" :variant="kind === 'voice' ? 'secondary' : 'outline'" class="justify-start" :class="kind === 'voice' && 'border border-accent'" data-testid="kind-voice" @click="kind = 'voice'"><Volume2 :size="16" />Voice</Button>
      <Button type="button" role="radio" :aria-checked="kind === 'forum'" :variant="kind === 'forum' ? 'secondary' : 'outline'" class="justify-start" :class="kind === 'forum' && 'border border-accent'" data-testid="kind-forum" @click="kind = 'forum'"><MessageCircleQuestion :size="16" />Forum</Button>
    </div>
    <template v-if="kind === 'forum'">
      <FormField name="tags" label="Tags (a post needs at least one)" v-model="tags" placeholder="refunds, payments, mobile" />
      <label class="mb-3 grid gap-1 text-[13px]"><span class="font-medium">Answered first by (optional)</span>
        <select v-model="answeredBy" class="h-9 rounded-btn border border-input bg-card-bg px-2.5 text-[13.5px] text-text" data-testid="forum-answered-by-select">
          <option :value="null">Nobody: people answer</option>
          <option v-for="a in agents" :key="a.id" :value="a.id">{{ a.displayName }}</option>
        </select>
        <span class="text-xs text-muted">It gets each new post as if it had been mentioned.</span>
      </label>
    </template>
    <FormField name="name" label="Name" v-model="name" placeholder="checkout-app" />
    <FormField name="topic" label="Topic (optional)" v-model="topic" placeholder="What is this channel for?" />
    <label class="mb-4 flex cursor-pointer items-start gap-3 text-[13px]">
      <Switch v-model="isPrivate" class="mt-0.5" name="private" data-testid="private-switch" aria-label="Private" />
      <span><b class="font-medium">Private</b><br><span class="text-xs text-muted">Only the people and agents you add can see it. {{ project ? `Public channels in a project are open to its members.` : 'Public channels are open to everyone in the server.' }}</span></span>
    </label>
    <ErrorNote v-if="error" :message="error" class="mb-3" data-testid="form-error" />
    <div class="flex justify-end gap-2"><Button variant="outline" @click="closeModal">Cancel</Button><Button type="submit" :disabled="busy || !name.trim()"><Spinner v-if="busy" size="sm" />Create channel</Button></div>
  </form>
</template>
