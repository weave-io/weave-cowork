<script setup lang="ts">
import { ref } from 'vue'
import { closeModal } from '../../store'
import AppDialog from '../AppDialog.vue'
import AgentForm from '../agents/AgentForm.vue'

// Edit agent, from the member list beside a channel; an agent's page has the same form as its Who it is tab.
defineProps<{ agentId: number }>()
const handle = ref('')
</script>
<template>
  <AppDialog :title="`Edit @${handle || 'agent'}`" wide @close="closeModal">
    <AgentForm :agent-id="agentId" :on-cancel="closeModal" @loaded="handle = $event" />
  </AppDialog>
</template>
