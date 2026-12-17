<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useRouter } from 'vue-router'
import { TriangleAlert, UserPlus } from 'lucide-vue-next'
import { get, put, del, ApiError } from '../../api'
import { isCopilot, type ModelProvider } from '../../modelProviders'
import { store, loadBootstrap, openModal } from '../../store'
import { confirmAction, type ConfirmOptions } from '@/components/ui/confirm'
import SettingsPage from './SettingsPage.vue'
import MemberAvatar from '../MemberAvatar.vue'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { ErrorNote } from '@/components/ui/error-note'

// Settings › People (the person half of what was People & agents): everyone who signed in; an admin makes or unmakes admins and removes people.
// While a team agent uses someone's own Copilot plan, an admin is told whose, beside inviting people (decided 17 December 2026, 2A): anyone
// invited can give those agents work, and it spends that person's plan.
const router = useRouter()
const ownPlans = ref<ModelProvider[]>([])
onMounted(async () => {
  if (!store.isAdmin) return
  try { ownPlans.value = (await get<{ providers: ModelProvider[] }>('/settings/models/providers')).providers.filter(p => isCopilot(p) && p.usedBy > 0) } catch { /* only a note */ }
})
const people = computed(() => store.members.filter(m => m.kind === 'person' && !m.removed))
const error = ref('')
async function run(fn: () => Promise<unknown>, confirm?: ConfirmOptions) {
  if (confirm && !(await confirmAction({ destructive: true, ...confirm }))) return
  error.value = ''
  try { await fn(); await loadBootstrap() } catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' }
}
</script>
<template>
  <SettingsPage title="People">
    <template #description>Everyone who signed in to {{ store.serverName }}. Agents are on <button type="button" class="cursor-pointer border-0 bg-transparent p-0 text-accent-text hover:underline" data-testid="people-to-agents" @click="router.push('/settings/agents')">Agents</button>.</template>
    <template v-if="store.isAdmin" #actions><Button size="sm" variant="outline" data-testid="settings-invite-people" @click="openModal('invite-people')"><UserPlus :size="14" />Invite people</Button></template>
    <div v-for="p in ownPlans" :key="p.id" class="banner" data-testid="own-plan-banner">
      <TriangleAlert :size="15" aria-hidden="true" />
      <span><b class="font-semibold">Team agents here use {{ p.account ? `${p.account}'s` : "one person's" }} own Copilot plan</b> ({{ p.name }}). Anyone you invite can give them work, and that work spends {{ p.account ? `${p.account}'s` : "that person's" }} Copilot requests.
        <span class="m">Fine for people you trust on a server you run for yourself. For a team, add a company key in <button type="button" class="lnk" data-testid="own-plan-to-models" @click="router.push('/settings/models')">Models</button> and move the team agents to it.</span></span>
    </div>
    <h3 class="m-0 mb-1 text-[11px] font-semibold tracking-[0.05em] text-muted uppercase">People — {{ people.length }}</h3>
    <ul class="m-0 list-none p-0" data-testid="people-list">
      <li v-for="m in people" :key="m.id" class="flex flex-wrap items-center gap-2.5 border-b border-border py-2" :data-person="m.handle">
        <MemberAvatar :member="m" size="sm" /><span class="font-medium">{{ m.displayName }}</span><span class="text-xs text-muted">@{{ m.handle }}</span>
        <Badge v-if="m.role === 'admin'" variant="outline" class="rounded-[5px] border-accent px-1.5 py-0 text-[11px] font-normal text-accent-text">admin</Badge>
        <span v-if="store.isAdmin && m.id !== store.meId" class="ml-auto flex gap-1.5">
          <Button size="sm" variant="outline" data-testid="toggle-admin" @click="run(() => put(`/people/${m.id}/role`, { role: m.role === 'admin' ? 'member' : 'admin' }))">{{ m.role === 'admin' ? 'Remove admin' : 'Make admin' }}</Button>
          <Button size="sm" variant="outline" class="text-error-text" data-testid="remove-person" @click="run(() => del(`/people/${m.id}`), { title: `Remove ${m.displayName}?`, body: `They leave ${store.serverName}, and their agents go too.`, confirmLabel: 'Remove person' })">Remove</Button>
        </span>
      </li>
    </ul>
    <ErrorNote v-if="error" :message="error" class="mt-3" />
  </SettingsPage>
</template>
<style scoped>
.banner { display: flex; gap: 9px; align-items: flex-start; padding: 9px 12px; border-radius: var(--radius-btn); font-size: 13px; margin: 0 0 14px;
  background: color-mix(in srgb, var(--idle) 9%, transparent); border: 1px solid color-mix(in srgb, var(--idle) 35%, transparent); }
.banner > svg { flex: none; color: var(--idle-text); margin-top: 2px; }
.banner .m { color: var(--muted); display: block; font-size: 12.5px; margin-top: 2px; }
.lnk { cursor: pointer; border: 0; background: transparent; padding: 0; font: inherit; color: var(--accent-text); }
.lnk:hover { text-decoration: underline; }
</style>
