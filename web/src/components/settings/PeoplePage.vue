<script setup lang="ts">
import { computed, ref } from 'vue'
import { useRouter } from 'vue-router'
import { UserPlus } from 'lucide-vue-next'
import { put, del, ApiError } from '../../api'
import { store, loadBootstrap, openModal } from '../../store'
import { confirmAction, type ConfirmOptions } from '@/components/ui/confirm'
import SettingsPage from './SettingsPage.vue'
import MemberAvatar from '../MemberAvatar.vue'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { ErrorNote } from '@/components/ui/error-note'

// Settings › People (the person half of what was People & agents): everyone who signed in; an admin makes or unmakes admins and removes people.
const router = useRouter()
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
