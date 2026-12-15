<script setup lang="ts">
import { computed, ref } from 'vue'
import { useRouter } from 'vue-router'
import { Copy, Check, Hash } from 'lucide-vue-next'
import { post, ApiError } from '../../../api'
import { store } from '../../../store'
import { agentSettingsPath } from '../../../settings'
import MemberAvatar from '../../MemberAvatar.vue'
import StatusDot from '../../StatusDot.vue'
import { Button } from '@/components/ui/button'
import { ErrorNote } from '@/components/ui/error-note'

// When New agent has made the agent (the prototype's "@reviewer is ready"). A personal agent first needs its runner: the one-time code and the command
// to run on its machine, as before, waiting here until it connects. Then: a link to its project's channel (or a channel it joined) and to its page.
export interface Made {
  agentId: number; handle: string; teamAgent: boolean; command?: string; machine: string | null
  /** where to mention it first: its first project's first text channel, or a channel it joined */
  channelId: number | null
  /** what didn't go through after it was made (enabling it in a project, joining a channel), said as the server said it */
  problems: string[]
}
const props = defineProps<{ made: Made }>()
const router = useRouter()
const agent = computed(() => store.members.find(m => m.id === props.made.agentId))
const ready = computed(() => props.made.teamAgent || !!agent.value?.online)
const channel = computed(() => store.channels.find(c => c.id === props.made.channelId) ?? null)
const command = ref(props.made.command ?? ''), copied = ref(false), error = ref('')
async function copy() { try { await navigator.clipboard.writeText(command.value); copied.value = true } catch { /* http */ } }
async function newCode() {
  error.value = ''
  try { command.value = (await post<{ command: string }>(`/agents/${props.made.agentId}/code`)).command; copied.value = false }
  catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' }
}
</script>
<template>
  <div v-if="!ready" class="mx-auto max-w-[640px]" data-testid="connect-runner">
    <h1 class="pt">Connect @{{ made.handle }}</h1>
    <p class="pd">On {{ made.machine ?? 'the machine where it should work' }}, run this. The code works once and expires in 10 minutes.</p>
    <div class="cmd"><code data-testid="runner-command">{{ command }}</code><Button size="sm" variant="outline" type="button" @click="copy"><Check v-if="copied" :size="14" /><Copy v-else :size="14" />{{ copied ? 'Copied' : 'Copy' }}</Button></div>
    <p class="wait"><StatusDot state="waiting" /><span>Waiting for its runner to connect… It stays connected while it runs. Next time, <code>cowork-runner run</code> serves every agent saved on that machine.</span></p>
    <Button size="sm" variant="outline" type="button" class="mt-3" @click="newCode">Get a new code</Button>
    <ErrorNote v-if="error" :message="error" class="mt-3" />
  </div>
  <div v-else class="hero-done" data-testid="agent-ready" :data-handle="made.handle">
    <MemberAvatar v-if="agent" :member="agent" size="lg" class="mx-auto mb-3" />
    <h1 class="pt flex items-center justify-center gap-2"><StatusDot v-if="!made.teamAgent" state="online" />@{{ made.handle }} is ready</h1>
    <p class="pd mx-auto">
      <template v-if="made.teamAgent">Mention <b>@{{ made.handle }}</b> in {{ channel ? `#${channel.name}` : 'its project' }}: a pool starts its sandbox for that thread, usually within a few seconds.</template>
      <template v-else>It's connected{{ agent?.runnerHost ? ` on ${agent.runnerHost}` : '' }}. Mention <b>@{{ made.handle }}</b> {{ channel ? `in #${channel.name}` : 'in a channel it’s in' }}, or message it.</template>
    </p>
    <div class="flex flex-wrap justify-center gap-2">
      <Button v-if="channel" type="button" data-testid="ready-go-channel" @click="router.push(`/c/${channel.id}`)"><Hash :size="14" />Go to #{{ channel.name }}</Button>
      <Button :variant="channel ? 'outline' : 'default'" type="button" data-testid="ready-open-agent" @click="router.push(agentSettingsPath(made.handle))">Open its page</Button>
    </div>
    <ErrorNote v-for="p in made.problems" :key="p" :message="p" class="mx-auto mt-4 max-w-[560px] text-left" data-testid="ready-problem" />
  </div>
</template>
