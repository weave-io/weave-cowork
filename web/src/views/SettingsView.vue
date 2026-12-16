<script setup lang="ts">
import { computed } from 'vue'
import { useRoute } from 'vue-router'
import { store } from '../store'
import { ADMIN_ONLY, type SettingsPlace } from '../settings'
import SettingsPage from '../components/settings/SettingsPage.vue'
import ProfilePage from '../components/settings/ProfilePage.vue'
import AgentsPage from '../components/settings/AgentsPage.vue'
import AgentPage from '../components/settings/AgentPage.vue'
import NewAgent from '../components/settings/NewAgent.vue'
import WhereAgentsRun from '../components/settings/WhereAgentsRun.vue'
import YourMachines from '../components/settings/YourMachines.vue'
import GetStarted from '../components/settings/GetStarted.vue'
import ModelsPage from '../components/settings/ModelsPage.vue'
import PeoplePage from '../components/settings/PeoplePage.vue'
import Services from '../components/settings/Services.vue'
import Connections from '../components/settings/Connections.vue'
import CanvasPackages from '../components/settings/CanvasPackages.vue'
import GeneralPage from '../components/settings/GeneralPage.vue'
import EmojiPage from '../components/settings/EmojiPage.vue'
import Updates from '../components/settings/Updates.vue'
import Audit from '../components/settings/Audit.vue'
import MemorySettings from '../components/settings/MemorySettings.vue'
import NewProject from '../components/modals/NewProject.vue'
import ProjectSettings from './ProjectSettings.vue'

// The page beside Settings' list: one section (docs/build/settings.md, slice 1), New agent (slice 3), or one agent's page (slice 2), which anyone who may see the agent
// opens. Sections for admins only say so to anyone else, as the server would; Where agents run is Your machines for them (slice 4).
const props = defineProps<{ place: SettingsPlace }>()
const route = useRoute()
const allowed = computed(() => store.isAdmin || !(ADMIN_ONLY as readonly string[]).includes(props.place.section ?? ''))
const query = (k: string) => typeof route.query[k] === 'string' ? route.query[k] as string : null
</script>
<template>
  <SettingsPage v-if="!allowed" title="Only admins see this" description="An admin of this server sets it up." />
  <GetStarted v-else-if="place.section === 'get-started'" />
  <ProfilePage v-else-if="place.section === 'profile'" />
  <AgentsPage v-else-if="place.section === 'agents'" />
  <NewAgent v-else-if="place.section === 'new-agent'" />
  <AgentPage v-else-if="place.section === 'agent' && place.agentHandle" :key="place.agentHandle" :handle="place.agentHandle" />
  <WhereAgentsRun v-else-if="place.section === 'where-agents-run' && store.isAdmin" />
  <YourMachines v-else-if="place.section === 'where-agents-run'" />
  <ModelsPage v-else-if="place.section === 'models'" />
  <PeoplePage v-else-if="place.section === 'people'" />
  <Services v-else-if="place.section === 'services'" />
  <Connections v-else-if="place.section === 'connections'" :key="route.fullPath" :just-added="query('connected')" :error="query('connection-error')" />
  <CanvasPackages v-else-if="place.section === 'canvas-packages'" />
  <GeneralPage v-else-if="place.section === 'general'" />
  <EmojiPage v-else-if="place.section === 'emoji'" />
  <Updates v-else-if="place.section === 'updates'" />
  <Audit v-else-if="place.section === 'audit'" />
  <MemorySettings v-else-if="place.section === 'memory'" />
  <SettingsPage v-else-if="place.section === 'new-project'" title="New project" description="A project groups channels, its repositories and folders, and what its agents may use. Its lead decides the rest.">
    <NewProject page />
  </SettingsPage>
  <ProjectSettings v-else-if="place.section === 'project' && place.projectId != null" :key="place.projectId" :project-id="place.projectId" class="min-h-0 min-w-0 flex-1" />
</template>
