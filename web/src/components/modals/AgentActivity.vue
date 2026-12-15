<script setup lang="ts">
import { computed } from 'vue'
import { closeModal, memberById } from '../../store'
import AppDialog from '../AppDialog.vue'
import AgentActivityBody from '../agents/AgentActivityBody.vue'

// An agent's activity, from the member list beside a channel; an agent's page shows the same as its Activity tab.
const props = defineProps<{ agentId: number }>()
const member = computed(() => memberById(props.agentId))
</script>
<template>
  <AppDialog :title="`${member?.displayName ?? 'Agent'} · activity`" wide @close="closeModal">
    <AgentActivityBody :agent-id="agentId" />
  </AppDialog>
</template>
