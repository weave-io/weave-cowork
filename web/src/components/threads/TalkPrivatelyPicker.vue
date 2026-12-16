<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { memberById, openModal, store } from '../../store'
import { inPickerOrder, loadTalkable, pickerLine, projectFor, type SideAbout, type TalkableAgent } from '../../sideConversations'
import { DropdownMenuItem, DropdownMenuLabel, DropdownMenuSeparator } from '@/components/ui/dropdown-menu'
import { Spinner } from '@/components/ui/spinner'
import MemberAvatar from '../MemberAvatar.vue'
import AgentBadge from '../AgentBadge.vue'

// Talk privately's agent picker (side conversations, slice 1), inside a post's menu or the thread's ⋯: the agents this person could message
// directly, and the others greyed out with the reason. Picking one opens Talk privately to write the message.
const props = defineProps<{ about: SideAbout; label: string }>()
const agents = ref<TalkableAgent[] | null>(null)
onMounted(async () => { agents.value = await loadTalkable() })
const threadsProject = computed(() => store.channels.find(c => c.id === props.about.channelId)?.projectId ?? null)
const rows = computed(() => inPickerOrder(agents.value ?? []).map(a => ({ a, m: memberById(a.agentId) })).filter(x => x.m && !x.m.removed))
const pick = (a: TalkableAgent) => openModal('talk-privately', { about: props.about, label: props.label, agentId: a.agentId, projectId: projectFor(a, threadsProject.value)?.id ?? null })
</script>
<template>
  <DropdownMenuLabel class="text-[12px] font-normal tracking-normal normal-case text-muted">Talk privately about {{ label }} with</DropdownMenuLabel>
  <div v-if="agents === null" class="flex items-center gap-2 px-2 py-1.5 text-[12.5px] text-muted"><Spinner class="size-3.5" />Finding your agents…</div>
  <div v-else-if="!rows.length" class="px-2 py-1.5 text-[12.5px] text-muted" data-testid="talk-privately-none">There are no agents here yet.</div>
  <div class="max-h-[300px] overflow-y-auto" data-testid="talk-privately-agents">
    <DropdownMenuItem v-for="{ a, m } in rows" :key="a.agentId" :disabled="!a.mayMessage" :data-agent="m!.handle" :aria-disabled="!a.mayMessage"
      class="items-center gap-2.5 py-1.5 data-[disabled]:opacity-100" @select="pick(a)">
      <MemberAvatar :member="m" size="sm" :class="!a.mayMessage ? 'opacity-55' : undefined" />
      <span class="min-w-0 flex-1">
        <span class="flex items-center gap-1.5 text-[13.5px] font-medium" :class="!a.mayMessage && 'opacity-55'">{{ m!.handle }}<AgentBadge /></span>
        <span class="block text-[12px] whitespace-normal" :class="a.mayMessage ? 'text-muted' : 'text-idle-text'" data-testid="talk-privately-why">{{ pickerLine(a, threadsProject) }}</span>
      </span>
    </DropdownMenuItem>
  </div>
  <DropdownMenuSeparator />
  <DropdownMenuLabel class="text-[12px] font-normal tracking-normal normal-case whitespace-normal text-muted">Only you and the agent will see it. Nobody in the thread is told.</DropdownMenuLabel>
</template>
