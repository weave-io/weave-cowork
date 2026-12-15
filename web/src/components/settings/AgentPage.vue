<script setup lang="ts">
import { computed, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { del, ApiError } from '../../api'
import { store, loadBootstrap, memberById } from '../../store'
import { confirmAction } from '@/components/ui/confirm'
import SettingsPage from './SettingsPage.vue'
import AgentAccess from './AgentAccess.vue'
import AgentWhere from './AgentWhere.vue'
import AgentForm from '../agents/AgentForm.vue'
import AgentActivityBody from '../agents/AgentActivityBody.vue'
import MemberAvatar from '../MemberAvatar.vue'
import AgentBadge from '../AgentBadge.vue'
import StatusDot from '../StatusDot.vue'
import { Button } from '@/components/ui/button'
import { ErrorNote } from '@/components/ui/error-note'

// An agent's page in Settings (docs/build/settings.md, slice 2; the prototype's step 9), at /settings/agents/<handle>, for anyone who may see the
// agent. Its tabs: What it may do (first), Where it runs, Who it is, Activity; the tab is in the address (?tab=) so a link can open one. Its
// owner or an admin changes who it is and removes it.
const props = defineProps<{ handle: string }>()
const route = useRoute(), router = useRouter()
const agent = computed(() => store.members.find(m => m.kind === 'agent' && !m.removed && m.handle === props.handle) ?? null)
const tabs = [['access', 'What it may do'], ['where', 'Where it runs'], ['profile', 'Who it is'], ['activity', 'Activity']] as const
type Tab = typeof tabs[number][0]
const tab = computed<Tab>(() => tabs.some(([k]) => k === route.query.tab) ? route.query.tab as Tab : 'access')
const pick = (k: Tab) => router.replace({ query: { ...route.query, tab: k === 'access' ? undefined : k } })
const team = computed(() => agent.value?.placement === 'pool')
const owner = computed(() => memberById(agent.value?.ownerId ?? 0)?.displayName ?? 'someone')
const mayAdmin = computed(() => !!agent.value && (store.isAdmin || agent.value.ownerId === store.meId))
const state = computed(() => agent.value?.online ? 'online' : team.value || agent.value?.connected ? 'offline' : 'not connected')
const error = ref('')
async function remove() {
  const a = agent.value; if (!a) return
  error.value = ''
  if (!(await confirmAction({ destructive: true, title: `Remove ${a.displayName}?`, body: 'The agent is removed from the server.', confirmLabel: 'Remove agent' }))) return
  try { await del(`/agents/${a.id}`); await loadBootstrap(); router.push('/settings/agents') }
  catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' }
}
const crumb = { label: 'Agents', path: '/settings/agents' }
</script>
<template>
  <SettingsPage v-if="!agent" title="No such agent" description="It may have been removed." :crumb="crumb" />
  <SettingsPage v-else :title="`@${agent.handle}`" :crumb="crumb">
    <template v-if="mayAdmin" #actions><Button size="sm" variant="ghost" class="text-error-text" data-testid="remove-agent" @click="remove">Remove</Button></template>
    <template #head>
      <div class="mb-4 flex items-center gap-3.5" data-testid="agent-head">
        <MemberAvatar :member="agent" size="lg" status />
        <div class="min-w-0">
          <h1 class="m-0 flex flex-wrap items-center gap-2 text-[19px] font-[650] tracking-[-0.01em]">@{{ agent.handle }} <AgentBadge /></h1>
          <p class="m-0 flex flex-wrap items-center gap-x-1.5 text-[13px] text-muted" data-testid="agent-kind">
            <span>{{ team ? 'Team agent' : `${owner}'s personal agent` }}</span><template v-if="agent.about"><span aria-hidden="true">·</span><span>{{ agent.about }}</span></template>
            <span aria-hidden="true">·</span><span class="inline-flex items-center gap-1"><StatusDot :state="agent.online ? 'online' : 'offline'" />{{ state }}</span>
          </p>
        </div>
      </div>
      <ErrorNote v-if="error" :message="error" class="mb-3" />
      <div class="tabs" role="tablist" aria-label="About this agent">
        <button v-for="[k, label] in tabs" :key="k" type="button" role="tab" :aria-selected="tab === k" :data-tab="k" @click="pick(k)">{{ label }}</button>
      </div>
    </template>
    <AgentAccess v-if="tab === 'access'" :key="agent.id" :agent="agent" />
    <AgentWhere v-else-if="tab === 'where'" :agent="agent" />
    <template v-else-if="tab === 'profile'">
      <AgentForm v-if="mayAdmin" :key="agent.id" :agent-id="agent.id" />
      <div v-else data-testid="agent-profile-readonly">
        <p class="mt-0 text-[13px] text-muted">Only {{ team ? 'an admin' : `${owner} or an admin` }} changes who it is.</p>
        <dl class="m-0 grid grid-cols-[150px_1fr] gap-x-3.5 gap-y-2.5 text-[13px] max-sm:grid-cols-1 max-sm:gap-y-0.5">
          <dt class="text-muted">Display name</dt><dd class="m-0 max-sm:mb-2">{{ agent.displayName }}</dd>
          <dt class="text-muted">About</dt><dd class="m-0">{{ agent.about || 'Nothing yet.' }}</dd>
        </dl>
      </div>
    </template>
    <AgentActivityBody v-else :key="agent.id" :agent-id="agent.id" />
  </SettingsPage>
</template>
<style scoped>
.tabs { display: flex; gap: 2px; margin: 0 0 18px; border-bottom: 1px solid var(--border); overflow-x: auto; }
.tabs button { border: 0; background: none; padding: 8px 12px; margin-bottom: -1px; font-size: 13px; color: var(--muted); cursor: pointer; border-bottom: 2px solid transparent; white-space: nowrap; }
.tabs button:hover { color: var(--text); }
.tabs button[aria-selected="true"] { color: var(--text); font-weight: 500; border-bottom-color: var(--accent); }
</style>
