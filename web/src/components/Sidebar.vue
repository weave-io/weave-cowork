<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { ChevronDown, Lock, Volume2, Plus, Mic, MicOff, LogOut, Palette, UserPlus, Bot, Check, Bell, Smile, Search, Settings, Settings2, FolderPlus, Folder, Copy, Bookmark, Zap, Brain, BookOpen } from 'lucide-vue-next'
import { useRoute, useRouter } from 'vue-router'
import { searchShortcut } from '../search'
import { versionForReport, versionLabel } from '../version'
import { navOpen } from '../layout'
import { newAgentPath } from '../settings'
import { store, me, openModal, signOut, memberById } from '../store'
import { voice, leaveVoice, toggleMute } from '../voice'
import { selection, setTheme, themes, type ThemeSelection } from '../theme'
import { Button } from '@/components/ui/button'
import {
  DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuLabel, DropdownMenuRadioGroup, DropdownMenuRadioItem,
  DropdownMenuSeparator, DropdownMenuSub, DropdownMenuSubContent, DropdownMenuSubTrigger, DropdownMenuTrigger,
} from '@/components/ui/dropdown-menu'
import MemberAvatar from './MemberAvatar.vue'
import StatusDot from './StatusDot.vue'
import DirectEntry from './DirectEntry.vue'
import { loadLatestSides } from '../sideConversations'
import { statusLine } from '../status'
import ChannelEntry from './threads/ChannelEntry.vue'

defineProps<{ channelId: number | null; projectId?: number | null; threadId?: number | null }>()
const emit = defineEmits<{ go: [id: number]; project: [id: number] }>()
// admins: a pool has been offline past the grace period (brief 1.1): the server menu and its Settings say so (Settings › Where agents run)
const poolOffline = computed(() => store.isAdmin && (store.pools?.offline.length ?? 0) > 0)
// admins: updates are failing (ideas/version-and-updates, decision 4): a dot on the server menu and its Settings (Settings › Updates), beside the bar across the app
const updatesFailing = computed(() => store.isAdmin && store.updates != null)
const menuDot = computed(() => [poolOffline.value ? 'A pool is offline' : '', updatesFailing.value ? 'Updates are failing' : ''].filter(Boolean).join('; '))
// channels outside any project; each project is a group of its own (text first, then voice)
const text = computed(() => store.channels.filter(c => (c.kind === 'text' || c.kind === 'forum') && c.projectId == null))
// direct and group messages (slice 6), the newest first
const directs = computed(() => store.channels.filter(c => c.kind === 'direct').sort((a, b) => b.id - a.id))
const voices = computed(() => store.channels.filter(c => c.kind === 'voice' && c.projectId == null))
const groups = computed(() => store.projects.map(p => ({
  project: p,
  channels: store.channels.filter(c => c.projectId === p.id && c.kind !== 'direct' && c.kind !== 'library').sort((a, b) => Number(a.kind === 'voice') - Number(b.kind === 'voice') || a.name.localeCompare(b.name)),
})))
const route = useRoute(), router = useRouter()
// Automations: each project's row, with how many it has; open while its list or one of them is showing
const automationsIn = (projectId: number) => store.automations.filter(a => a.projectId === projectId).length
const automationsOpen = (projectId: number) => route.path.startsWith(`/p/${projectId}/automations`)
function openAutomations(projectId: number) { navOpen.value = false; if (route.path !== `/p/${projectId}/automations`) router.push(`/p/${projectId}/automations`) }
// Library (Library, slice 3): each project whose library is on, open while its catalogue is showing
const libraryOn = (projectId: number) => store.libraries.includes(projectId)
const libraryOpen = (projectId: number) => route.path === `/p/${projectId}/library`
function openLibrary(projectId: number) { navOpen.value = false; if (!libraryOpen(projectId)) router.push(`/p/${projectId}/library`) }
const searching = computed(() => route.path === '/search')
const activity = computed(() => route.path === '/activity')
function openActivity() { navOpen.value = false; if (!activity.value) router.push('/activity') }
const laterOpen = computed(() => route.path === '/later')
function openLater() { navOpen.value = false; if (!laterOpen.value) router.push('/later') }
// Memory (memory, slice 1): what agents carry from one thread to the next, in the layers this person may see
const memoryOpen = computed(() => route.path === '/memory')
function openMemory() { navOpen.value = false; if (!memoryOpen.value) router.push('/memory') }
// the server menu's quick actions, then Settings (docs/build/settings.md): what used to be its dialogs are Settings' pages
function openSettings() { navOpen.value = false; router.push('/settings') }
function openSearch() { navOpen.value = false; if (!searching.value) router.push('/search') }
const themeLabel = computed(() => selection.value === 'system' ? 'System' : themes.find(t => t.id === selection.value)?.label)
// Activity (everyday conversation, slice 4): unread mentions, requests (something only this person can do so an agent can take work it
// couldn't) and asks they answer; reactions never count
const inbox = computed(() => store.unread.mentions + (store.unread.requests ?? 0) + (store.unread.asks ?? 0) + (store.unread.reminders ?? 0) + (store.unread.notSent ?? 0))
const inboxLabel = computed(() => [store.unread.mentions ? `${store.unread.mentions} unread mentions` : '', (store.unread.requests ?? 0) + (store.unread.asks ?? 0) ? `${(store.unread.requests ?? 0) + (store.unread.asks ?? 0)} waiting for you` : ''].filter(Boolean).join(', '))
// which version of CoWork the server runs, for everyone at the bottom of the server menu; the copy is for a bug report
const version = computed(() => versionLabel(store.serverVersion))
const copied = ref(false)
async function copyVersion() {
  try { await navigator.clipboard.writeText(versionForReport(store.serverVersion)); copied.value = true; setTimeout(() => { copied.value = false }, 1500) } catch { /* not allowed on http */ }
}
// under Direct messages, what the latest side conversation in each is about (side conversations, slice 3): asked again as the server's views move
watch(() => store.viewsVersion, () => { void loadLatestSides() }, { immediate: true })
</script>
<template>
  <nav class="flex min-h-0 min-w-0 flex-1 flex-col" aria-label="Channels">
    <DropdownMenu>
      <DropdownMenuTrigger as-child>
        <button type="button" class="mx-1 mt-1 mb-1 flex h-10 items-center justify-between gap-2 rounded-btn border-0 bg-transparent px-2.5 text-left text-[15px] font-semibold text-text transition-colors hover:bg-text/5" data-testid="server-menu">
          <span class="truncate">{{ store.serverName }}</span>
          <span v-if="menuDot" class="ml-auto size-2 shrink-0 rounded-full bg-idle" role="img" :aria-label="menuDot" :title="menuDot" :data-testid="poolOffline ? 'server-menu-pool-dot' : 'server-menu-updates-dot'" />
          <ChevronDown :size="14" class="shrink-0 text-muted" :class="!menuDot && 'ml-auto'" aria-hidden="true" />
        </button>
      </DropdownMenuTrigger>
      <!-- 240px, as the prototype (mockups/cowork/updates.html): room for the widest version, "CoWork 30 May 2030 · 0404040", beside its copy button -->
      <DropdownMenuContent align="start" class="w-60">
        <DropdownMenuItem v-if="store.isAdmin" data-testid="menu-invite-people" @select="openModal('invite-people')"><UserPlus />Invite people</DropdownMenuItem>
        <DropdownMenuItem data-testid="menu-invite-agent" @select="router.push(newAgentPath)"><Bot />New agent</DropdownMenuItem>
        <DropdownMenuItem data-testid="menu-new-project" @select="openModal('new-project')"><FolderPlus />New project</DropdownMenuItem>
        <DropdownMenuSeparator />
        <DropdownMenuItem data-testid="menu-settings" @select="openSettings"><Settings />Settings<span v-if="menuDot" class="ml-auto size-2 rounded-full bg-idle" :aria-label="menuDot" data-testid="menu-settings-dot" /></DropdownMenuItem>
        <DropdownMenuSeparator />
        <DropdownMenuItem class="gap-1.5 text-[12px] text-muted" data-testid="server-version" title="Copy the version, for a bug report" @select.prevent="copyVersion">
          <span class="truncate">CoWork {{ version ?? 'build without a version' }}</span>
          <span class="ml-auto flex shrink-0 items-center" aria-live="polite"><template v-if="copied"><Check :size="13" aria-hidden="true" data-testid="server-version-copied" /><span class="sr-only">Copied</span></template><Copy v-else :size="13" aria-label="Copy" /></span>
        </DropdownMenuItem>
      </DropdownMenuContent>
    </DropdownMenu>

    <div class="thin-scrollbar min-h-0 flex-1 overflow-auto px-1 pb-2">
      <button type="button" class="chan mt-1" :class="{ unread: inbox > 0, active: activity }" :aria-current="activity ? 'page' : undefined" data-testid="activity" @click="openActivity">
        <Bell :size="14" class="shrink-0" aria-hidden="true" /><span class="truncate">Activity</span>
        <span v-if="inbox > 0" class="count" data-testid="activity-badge" :aria-label="inboxLabel">{{ inbox }}</span>
      </button>
      <button type="button" class="chan" :class="{ active: laterOpen }" :aria-current="laterOpen ? 'page' : undefined" data-testid="later" @click="openLater">
        <Bookmark :size="14" class="shrink-0" aria-hidden="true" /><span class="truncate">Later</span>
        <span v-if="store.unread.later" class="ml-auto text-[12px] text-muted" data-testid="later-count">{{ store.unread.later }}</span>
      </button>
      <button type="button" class="chan" :class="{ active: memoryOpen }" :aria-current="memoryOpen ? 'page' : undefined" data-testid="memory-nav" @click="openMemory">
        <Brain :size="14" class="shrink-0" aria-hidden="true" /><span class="truncate">Memory</span>
      </button>
      <button type="button" class="chan" :class="{ active: searching }" :aria-current="searching ? 'page' : undefined" data-testid="search-nav" @click="openSearch">
        <Search :size="14" class="shrink-0" aria-hidden="true" /><span class="truncate">Search</span>
        <kbd class="ml-auto font-sans text-[11px] text-muted">{{ searchShortcut }}</kbd>
      </button>
      <section v-for="g in groups" :key="g.project.id" :data-project="g.project.name" class="pt-3">
        <!-- session list B: a project is a quiet label with a folder; its actions show on hover and keyboard focus -->
        <div class="group flex items-center gap-1.5 px-2.5 pb-1 text-muted">
          <Folder :size="14" class="shrink-0" aria-hidden="true" />
          <span class="truncate text-[12.5px] font-medium" data-testid="project-name">{{ g.project.name }}</span>
          <span class="ml-auto flex opacity-0 transition-opacity group-hover:opacity-100 group-focus-within:opacity-100 max-md:opacity-100" :class="projectId === g.project.id && 'opacity-100'">
            <Button variant="toolbar-icon" size="toolbar" class="size-6" :class="projectId === g.project.id && 'text-accent-text'" :aria-label="`${g.project.name} settings`" title="Project settings" data-testid="project-settings" @click="emit('project', g.project.id)"><Settings2 :size="14" /></Button>
            <Button variant="toolbar-icon" size="toolbar" class="size-6" :aria-label="`Create a channel in ${g.project.name}`" title="Create a channel" @click="openModal('create-channel', { projectId: g.project.id })"><Plus :size="14" /></Button>
          </span>
        </div>
        <button type="button" class="chan" :class="{ active: automationsOpen(g.project.id) }" :aria-current="automationsOpen(g.project.id) ? 'page' : undefined" data-testid="project-automations" @click="openAutomations(g.project.id)">
          <Zap :size="14" class="shrink-0" aria-hidden="true" /><span class="truncate">Automations</span>
          <span class="ml-auto text-[12px] text-muted" data-testid="project-automations-count">{{ automationsIn(g.project.id) }}</span>
        </button>
        <button v-if="libraryOn(g.project.id)" type="button" class="chan" :class="{ active: libraryOpen(g.project.id) }" :aria-current="libraryOpen(g.project.id) ? 'page' : undefined" data-testid="sidebar-library" :data-project-id="g.project.id" @click="openLibrary(g.project.id)">
          <BookOpen :size="14" class="shrink-0" aria-hidden="true" /><span class="truncate">Library</span>
        </button>
        <template v-for="c in g.channels" :key="c.id">
          <ChannelEntry v-if="c.kind !== 'voice'" :channel="c" :active="c.id === channelId" :active-thread="c.id === channelId ? threadId ?? null : null" @go="emit('go', $event)" />
          <button v-else type="button" class="chan" :class="{ active: c.id === channelId }" :data-channel="c.name" :data-kind="c.kind" :aria-current="c.id === channelId ? 'true' : undefined" @click="emit('go', c.id)">
            <Volume2 :size="14" class="shrink-0" aria-hidden="true" />
            <span class="truncate">{{ c.name }}</span>
            <Lock v-if="c.isPrivate" :size="12" class="ml-auto shrink-0 opacity-70" aria-label="Private" />
          </button>
          <ul v-if="c.kind === 'voice' && store.voicePresence[c.id]?.length" class="m-0 mb-1 list-none py-0 pr-2 pl-[30px]" :data-voice-members="c.name">
            <li v-for="id in store.voicePresence[c.id]" :key="id" class="flex items-center gap-2 py-[3px] text-[12.5px] text-muted" :data-voice-member="memberById(id)?.handle">
              <MemberAvatar :member="memberById(id)" size="xs" /><span class="truncate">{{ memberById(id)?.displayName }}</span>
            </li>
          </ul>
        </template>
      </section>

      <div class="flex items-center justify-between px-2.5 pt-3 pb-1">
        <span class="text-[12.5px] font-medium text-muted">Channels</span>
        <Button variant="toolbar-icon" size="toolbar" class="size-6" aria-label="Create channel" data-testid="create-channel" @click="openModal('create-channel')"><Plus :size="14" /></Button>
      </div>
      <ChannelEntry v-for="c in text" :key="c.id" :channel="c" :active="c.id === channelId" :active-thread="c.id === channelId ? threadId ?? null : null" @go="emit('go', $event)" />

      <div v-if="voices.length" class="px-2.5 pt-4 pb-1"><span class="text-[12.5px] font-medium text-muted">Voice channels</span></div>
      <template v-for="c in voices" :key="c.id">
        <button type="button" class="chan" :class="{ active: c.id === channelId }" :data-channel="c.name" :data-kind="c.kind" :aria-current="c.id === channelId ? 'true' : undefined" @click="emit('go', c.id)">
          <Volume2 :size="14" class="shrink-0" aria-hidden="true" /><span class="truncate">{{ c.name }}</span>
          <Lock v-if="c.isPrivate" :size="12" class="ml-auto shrink-0 opacity-70" aria-label="Private" />
        </button>
        <ul v-if="store.voicePresence[c.id]?.length" class="m-0 mb-1 list-none py-0 pr-2 pl-[30px]" :data-voice-members="c.name">
          <li v-for="id in store.voicePresence[c.id]" :key="id" class="flex items-center gap-2 py-[3px] text-[12.5px] text-muted" :data-voice-member="memberById(id)?.handle">
            <MemberAvatar :member="memberById(id)" size="xs" /><span class="truncate">{{ memberById(id)?.displayName }}</span>
          </li>
        </ul>
      </template>
      <div class="flex items-center justify-between px-2.5 pt-4 pb-1">
        <span class="text-[12.5px] font-medium text-muted">Direct messages</span>
        <Button variant="toolbar-icon" size="toolbar" class="size-6" aria-label="New message" title="New message" data-testid="new-message" @click="openModal('new-message')"><Plus :size="14" /></Button>
      </div>
      <DirectEntry v-for="c in directs" :key="c.id" :channel="c" :active="c.id === channelId" @go="emit('go', $event)" />
      <button type="button" class="chan mt-3 text-accent-text" data-testid="new-project" @click="openModal('new-project')"><FolderPlus :size="14" class="shrink-0" aria-hidden="true" /><span class="truncate">New project</span></button>
    </div>

    <div v-if="voice.status === 'connected' && voice.channelId != null" class="mx-1 mb-1 flex items-center gap-2 rounded-card border border-border bg-card-bg px-2.5 py-1.5 text-[12.5px]" data-testid="voice-bar">
      <StatusDot state="online" /><span class="truncate font-medium">{{ store.channels.find(c => c.id === voice.channelId)?.name }}</span>
      <span class="ml-auto flex gap-1">
        <Button variant="toolbar-icon" size="toolbar" :aria-label="voice.muted ? 'Unmute' : 'Mute'" :title="voice.muted ? 'Unmute' : 'Mute'" @click="toggleMute"><MicOff v-if="voice.muted" :size="14" /><Mic v-else :size="14" /></Button>
        <Button variant="toolbar-icon-danger" size="sm" class="h-7 px-2 text-xs" @click="leaveVoice()">Leave</Button>
      </span>
    </div>

    <DropdownMenu>
      <DropdownMenuTrigger as-child>
        <button type="button" class="mx-1 mb-1 flex items-center gap-2.5 rounded-btn border-0 bg-transparent px-2.5 py-2 text-left text-[13px] text-text transition-colors hover:bg-text/5" data-testid="user-menu">
          <MemberAvatar :member="me" size="sm" />
          <span class="min-w-0 flex-1"><span class="block truncate font-medium" data-testid="me-name">{{ me?.displayName }}</span>
            <span class="block truncate text-[11.5px] text-muted" data-testid="me-status">{{ statusLine(me) || 'Set a status' }}</span></span>
          <ChevronDown :size="14" class="shrink-0 text-muted" aria-hidden="true" />
        </button>
      </DropdownMenuTrigger>
      <DropdownMenuContent align="start" side="top" class="w-56">
        <DropdownMenuLabel>Signed in as @{{ me?.handle }}</DropdownMenuLabel>
        <DropdownMenuItem data-testid="menu-status" @select="openModal('status')"><Smile />{{ me?.personStatus ? 'Change your status' : 'Set a status' }}</DropdownMenuItem>
        <DropdownMenuSub>
          <DropdownMenuSubTrigger data-testid="theme-menu"><Palette />Theme<span class="ml-auto pr-1 text-xs text-muted">{{ themeLabel }}</span></DropdownMenuSubTrigger>
          <DropdownMenuSubContent class="w-48">
            <DropdownMenuRadioGroup :model-value="selection" @update:model-value="setTheme($event as ThemeSelection)">
              <DropdownMenuRadioItem value="system" data-theme-option="system">System</DropdownMenuRadioItem>
              <DropdownMenuRadioItem v-for="t in themes" :key="t.id" :value="t.id" :data-theme-option="t.id">{{ t.label }}</DropdownMenuRadioItem>
            </DropdownMenuRadioGroup>
          </DropdownMenuSubContent>
        </DropdownMenuSub>
        <DropdownMenuSeparator />
        <DropdownMenuItem data-testid="sign-out" @select="signOut"><LogOut />Sign out</DropdownMenuItem>
      </DropdownMenuContent>
    </DropdownMenu>
  </nav>
</template>
<style scoped>
/* session list B: one weight, quiet until something needs you; the open row is a neutral tint */
.chan { width: 100%; min-width: 0; min-height: 32px; display: flex; align-items: center; gap: 8px; padding: 0 10px; margin: 1px 0; border: 0; border-radius: var(--radius-btn); background: transparent; color: var(--muted); text-align: left; cursor: pointer; font-size: 13px; line-height: 20px; transition: background var(--transition), color var(--transition); }
.chan:hover { background: color-mix(in srgb, var(--text) 5%, transparent); color: var(--text); }
.chan.active { background: color-mix(in srgb, var(--text) 8%, transparent); color: var(--text); font-weight: 500; }
.chan svg { color: var(--muted); }
.chan.unread { color: var(--text); font-weight: 500; }
.count { margin-left: auto; min-width: 18px; height: 18px; padding: 0 5px; border-radius: 9px; background: var(--accent); color: var(--accent-foreground, #fff); font-size: 11px; font-weight: 600; line-height: 18px; text-align: center; }
.chan.text-accent-text, .chan.text-accent-text svg { color: var(--accent-text); }
@media (max-width: 767px) { .chan { min-height: 38px; } }
</style>
