<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { store, currentChannel, openChannel, openThread, openModal, closeModal, markRead, markThreadRead, directPeople, channelLabel, channelAutomations } from '../store'
import { parseSettingsPath, projectSettingsPath, returnTo, settingsHome, settingsRedirect } from '../settings'
import { loadStartFacts, startProgress } from '../getStarted'
import SettingsNav from '../components/settings/SettingsNav.vue'
import SettingsView from './SettingsView.vue'
import { leaveSettings } from '../components/settings/leave'
import MemberAvatar from '../components/MemberAvatar.vue'
import { send as sendMessage, outgoingIn } from '../sending'
import OutgoingPost from '../components/OutgoingPost.vue'
import type { Post } from '../types'
import Sidebar from '../components/Sidebar.vue'
import PostItem from '../components/PostItem.vue'
import Composer from '../components/Composer.vue'
import ThreadPanel from '../components/ThreadPanel.vue'
import VoiceRoom from '../components/VoiceRoom.vue'
import MemberList from '../components/MemberList.vue'
import { Hash, Lock, Volume2, Menu, Users, Settings as SettingsIcon, MessageSquareText, MessagesSquare, Zap } from 'lucide-vue-next'
import ThreadView from '../components/threads/ThreadView.vue'
import ThreadsView from '../components/threads/ThreadsView.vue'
import { parseChannelPath, threadsPath } from '../threads'
import { Button } from '@/components/ui/button'
import { EmptyState } from '@/components/ui/empty-state'
import { TooltipProvider } from '@/components/ui/tooltip'
import Rail from '../components/shell/Rail.vue'
import PoolBar from '../components/shell/PoolBar.vue'
import UpdateBar from '../components/shell/UpdateBar.vue'
import AppDialog from '../components/AppDialog.vue'
import { isPhone, isWide, navOpen, membersOpen, membersHidden } from '../layout'
import MembersButton from '../components/shell/MembersButton.vue'
import CreateChannel from '../components/modals/CreateChannel.vue'
import ChannelSettings from '../components/modals/ChannelSettings.vue'
import InvitePeople from '../components/modals/InvitePeople.vue'
import EditAgent from '../components/modals/EditAgent.vue'
import ActivityView from './ActivityView.vue'
import ForumView from '../components/threads/ForumView.vue'
import NewMessage from '../components/modals/NewMessage.vue'
import ContinueThread from '../components/modals/ContinueThread.vue'
import StatusDialog from '../components/modals/StatusDialog.vue'
import LaterView from './LaterView.vue'
import MemoryView from './MemoryView.vue'
import LibraryView from './LibraryView.vue'
import PinsButton from '../components/PinsButton.vue'
import { Toast } from '@/components/ui/toast'
import AgentActivity from '../components/modals/AgentActivity.vue'
import SearchView from './SearchView.vue'
import { searchFocus } from '../search'
import NewProject from '../components/modals/NewProject.vue'
import AddAgentToProject from '../components/modals/AddAgentToProject.vue'
import AutomationsPage from './AutomationsPage.vue'
import ModelProviderDialog from '../components/modals/ModelProviderDialog.vue'
import ArtifactPage from '../components/artifacts/ArtifactPage.vue'
import { canvasOpenFor } from '../artifacts'
import { ResizeHandle } from '@/components/ui/resize-handle'
import { MEMBERS, THREAD_PANEL, useElementWidth, usePanelWidth } from '../panels'
import { watchesLine } from '../automations'
import { parseLibraryPath } from '../library'

const route = useRoute(), router = useRouter()
// /c/:id the channel, /c/:id/t/:root a thread's quick look beside it, /c/:id/threads All threads, /c/:id/threads/:root a thread's full view
const ids = computed(() => parseChannelPath(route.path))
const view = computed(() => ids.value.view)
// /settings/<section>: Settings beside the rail, in place of the channel list (docs/build/settings.md); a project's settings are there too
const settingsPlace = computed(() => parseSettingsPath(route.path))
// /p/:id/automations a project's automations, …/new a new one, …/:aid one of them, …/:aid/runs its runs, …/:aid/runs/:n one run (Automations)
const automationsPage = computed(() => {
  const m = /^\/p\/(\d+)\/automations(?:\/(new|\d+)(\/runs(?:\/(\d+))?)?)?\/?$/.exec(route.path)
  return m ? { projectId: Number(m[1]), automation: m[2] ?? null, runs: !!m[3], run: m[4] ? Number(m[4]) : null } : null
})
// /artifacts/:id: an artifact on its own page ("Open full view" in the canvas)
const artifactPage = computed(() => { const m = /^\/artifacts\/(\d+)\/?$/.exec(route.path); return m ? Number(m[1]) : null })
const scroller = ref<HTMLElement | null>(null)
const searching = computed(() => route.path === '/search')
const activityPage = computed(() => route.path === '/activity' || route.path === '/later')
// /memory: the memory layers this person may see (memory, slice 1)
const memoryPage = computed(() => route.path === '/memory')
// /p/:id/library: a project's library, its topics and cards (Library, slice 3)
const libraryPage = computed(() => parseLibraryPath(route.path))
// a page that isn't a channel: whatever channel was open stays loaded, but isn't read while you're away from it
const away = computed(() => searching.value || activityPage.value || memoryPage.value || libraryPage.value != null || settingsPlace.value != null)
const laterPage = computed(() => route.path === '/later')
// a direct message with one agent and nobody else (slice 7): every message goes to it, each its own thread
const directAgent = computed(() => { const c = currentChannel.value; if (c?.kind !== 'direct') return null; const others = directPeople(c); return others.length === 1 && others[0].kind === 'agent' ? others[0] : null })
// where the agents in a direct message work, and who can read their threads
const directNote = computed(() => {
  const c = currentChannel.value; if (c?.kind !== 'direct') return null
  const others = directPeople(c), agents = others.filter(m => m.kind === 'agent')
  const where = c.projectId != null ? `works in ${store.projects.find(p => p.id === c.projectId)?.name ?? 'its project'}` : agents.length ? `works in ${agents.length === 1 ? 'its' : 'their'} agent folder` : ''
  if (!agents.length) return others.length === 1 ? `Only you and ${others[0].displayName.split(' ')[0]} see this conversation` : `Only the ${others.length + 1} of you see this conversation`
  const own = agents.filter(a => a.ownerId != null && a.ownerId !== store.meId).map(a => `${a.displayName} runs on ${store.members.find(m => m.id === a.ownerId)?.displayName.split(' ')[0] ?? 'its owner'}'s machine, so they can read its threads`)
  return [agents.map(a => a.displayName).join(', ') + ' ' + where, ...own].join(' · ')
})
// older addresses now in Settings: a project's /p/<id>, and the return from connecting a service (a GitHub App's install page), which
// Settings › Connections reads to say it's connected, or why it isn't
const redirect = computed(() => settingsRedirect(route.path, route.query))
watch(redirect, r => { if (r) router.replace(r) }, { immediate: true })
// Settings on a computer always shows a section: the list alone is a phone's first step. An admin's opens on Get started until it's done (slice 4),
// so it waits for what Get started knows
watch([settingsPlace, isPhone, () => store.isAdmin, startProgress], ([p, phone, admin, started]) => {
  if (!p || p.section != null || phone) return
  const home = settingsHome(admin as boolean, started as number | null)
  // if Get started can't be read, Settings opens on Agents as before
  if (home) router.replace(home); else loadStartFacts().then(() => { if (startProgress.value == null && parseSettingsPath(route.path)?.section === null && !isPhone.value) router.replace('/settings/agents') })
}, { immediate: true })
// "← <server name>" goes back to wherever you were before Settings
watch(() => route.fullPath, path => { if (!path.startsWith('/settings') && !redirect.value) returnTo.value = path }, { immediate: true })

// Ctrl+K / ⌘K: search, from anywhere
function onKey(e: KeyboardEvent) {
  // Escape leaves Settings, as it closed the dialogs Settings replaced; not while a dialog, a menu or a list is open over it (that closes first)
  if (e.key === 'Escape' && settingsPlace.value && !e.defaultPrevented && !store.modal
    && !document.querySelector('[role=dialog], [role=alertdialog], [role=menu], [role=listbox]')) { leaveSettings(router); return }
  if (!(e.ctrlKey || e.metaKey) || e.key.toLowerCase() !== 'k' || e.altKey || e.shiftKey) return
  e.preventDefault(); navOpen.value = false
  if (searching.value) searchFocus.value++; else router.push('/search')
}
onMounted(() => window.addEventListener('keydown', onKey))
onBeforeUnmount(() => window.removeEventListener('keydown', onKey))

// a result opened from search: once its channel (or thread) is showing, scroll the post into view and light it for a moment
let focusRun = 0
async function focusPost(postId: number, channel: number, thread: number | null) {
  const mine = ++focusRun, until = Date.now() + 4000
  while (Date.now() < until && mine === focusRun) {
    const ready = store.feed.channelId === channel && !store.loadingFeed && (thread == null || store.feed.thread?.rootId === thread)
    const el = ready ? document.querySelector<HTMLElement>(`${thread != null ? (view.value === 'full' ? '[data-testid=thread-view] ' : '[data-testid=thread-panel] ') : '[data-testid=feed] '}[data-post="${postId}"]`) : null
    if (el) {
      await new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r)))     // after the panels' own scroll-to-bottom
      document.querySelectorAll('[data-focused]').forEach(x => { x.removeAttribute('data-focused'); x.classList.remove('post-flash') })
      el.scrollIntoView({ block: 'center' }); el.setAttribute('data-focused', 'true'); el.classList.add('post-flash')
      setTimeout(() => el.classList.remove('post-flash'), 2500)
      return
    }
    await new Promise(r => setTimeout(r, 50))
  }
}
watch(() => [route.query.post, ids.value.channel, ids.value.thread] as const, ([p, ch, t]) => {
  if (typeof p === 'string' && ch != null) focusPost(Number(p), ch, t)
}, { immediate: true })

// the URL is the source of truth for what's open; the channel list decides what you may open
watch([ids, () => store.channels.length], async () => {
  if (away.value || redirect.value) return
  const want = ids.value.channel
  const ok = want != null && store.channels.some(c => c.id === want)
  if (!ok) {
    const first = store.channels.find(c => c.name === 'general') ?? store.channels[0]
    if (automationsPage.value != null) { await openChannel(null); return }          // a project's automations: no channel open
    if (artifactPage.value != null) return                                       // an artifact's own page keeps whatever was open
    if (first && (want != null || route.path === '/' || route.path === '')) router.replace(`/c/${first.id}`)
    else if (!first) await openChannel(null)
    return
  }
  await openChannel(want)
  await openThread(ids.value.thread).catch(() => router.replace(`/c/${want}`))
}, { immediate: true })

// a thread that is open (beside the channel or in full) is a thread that is read: when it opens, and as replies arrive
watch(() => [away.value ? null : store.feed.thread?.rootId ?? null, store.feed.thread?.replies.length ?? 0] as const, ([id]) => { if (id != null) markThreadRead(id) }, { immediate: true })

// a channel that is open is a channel that is read: when it has unread messages (it was just opened, or something arrived), say so
watch(() => [away.value ? null : store.feed.channelId, store.unread.channels[String(store.feed.channelId)] ?? 0] as const, ([id, n]) => { if (id != null && n > 0) markRead(id) }, { immediate: true })

const posts = computed(() => store.feed.posts)
const outgoing = computed(() => outgoingIn(store.feed.channelId, null))
// an outgoing message that changes ("Sending…", "Didn't send") grows a line: the end stays in view
watch(() => [posts.value.length, outgoing.value.map(m => m.state + m.slow).join(), store.feed.channelId], async () => {
  await nextTick(); if (scroller.value) scroller.value.scrollTop = scroller.value.scrollHeight
}, { flush: 'post' })

// back from search to the channel that was open: its feed is drawn again, at the bottom
watch(searching, async s => { if (!s) { await nextTick(); if (scroller.value) scroller.value.scrollTop = scroller.value.scrollHeight } }, { flush: 'post' })

// brief 10: the quick look and the member list are sized by their handles and remembered. The member list's room leaves the quick look its
// minimum; the quick look gets what the member list leaves (so neither squeezes the channel below 360 px).
const area = ref<HTMLElement | null>(null)
const areaWidth = useElementWidth(area)
const panelShown = computed(() => view.value === 'panel' && !!store.feed.thread)
const membersShown = computed(() => !isPhone.value && !membersHidden.value && (!panelShown.value || isWide.value) && !(view.value === 'full' && canvasOpenFor(ids.value.thread)))
const membersWidth = usePanelWidth(MEMBERS, () => areaWidth.value - (panelShown.value ? THREAD_PANEL.min : 0), () => panelShown.value ? 220 : 244)
const panelWidth = usePanelWidth(THREAD_PANEL, () => areaWidth.value - (membersShown.value ? membersWidth.width.value : 0), () => 400)

const goChannel = (id: number) => { navOpen.value = false; router.push(`/c/${id}`) }
const goProject = (id: number) => { navOpen.value = false; router.push(projectSettingsPath(id)) }
const openT = (rootId: number) => router.push(`/c/${store.feed.channelId}/t/${rootId}`)
const closeT = () => router.push(`/c/${store.feed.channelId}`)

// a post that mentions an agent starts a thread on it: open it (if its channel is still the one showing)
const opened = (p: Post) => { if (p.hasThread && p.threadId == null && store.feed.channelId === p.channelId) openT(p.id) }

// the composer is free at once: the message waits at the end of the channel until the server has it (sending.ts)
async function send(text: string, fileIds: string[] = []) {
  const ch = store.feed.channelId
  if (ch == null) return
  const p = await sendMessage(ch, null, text, { fileIds })
  if (p) opened(p)
}
</script>
<template>
  <TooltipProvider :delay-duration="300">
    <div class="flex h-full flex-col bg-main-bg">
    <PoolBar />
    <UpdateBar />
    <div class="flex min-h-0 flex-1">
      <!-- desktop: the rail and the channel list sit on the window, the page beside them is set apart by its tone and one line (no card);
           the phone moves them behind the menu button -->
      <template v-if="!isPhone">
        <Rail />
        <div v-if="settingsPlace" class="flex w-[244px] min-w-0 shrink-0 flex-col"><SettingsNav :place="settingsPlace" /></div>
        <div v-else class="flex w-[244px] min-w-0 shrink-0 flex-col pt-1.5 pb-1 pr-1.5"><Sidebar :channel-id="away ? null : store.feed.channelId" :project-id="null" :thread-id="view === 'full' || view === 'panel' ? ids.thread : null" @go="goChannel" @project="goProject" /></div>
      </template>
      <template v-else-if="navOpen">
        <div class="fixed inset-0 z-40 bg-black/60" @click="navOpen = false" />
        <div class="fixed inset-y-0 left-0 z-50 flex w-[min(340px,calc(100%-56px))] border-r border-border bg-main-bg" data-testid="phone-nav">
          <Rail /><div class="flex min-w-0 flex-1 flex-col"><Sidebar :channel-id="away ? null : store.feed.channelId" :project-id="null" :thread-id="view === 'full' || view === 'panel' ? ids.thread : null" @go="goChannel" @project="goProject" /></div>
        </div>
      </template>

      <div ref="area" class="flex min-h-0 min-w-0 flex-1 overflow-hidden bg-panel-bg" :class="!isPhone && 'border-l border-border'"
        :style="{ '--thread-panel-w': `${panelWidth.width.value}px`, '--members-w': `${membersWidth.width.value}px` }">
        <template v-if="settingsPlace">
          <SettingsNav v-if="isPhone && settingsPlace.section == null" :place="settingsPlace" class="bg-main-bg" />
          <SettingsView v-else :place="settingsPlace" />
        </template>
        <SearchView v-else-if="searching" />
        <LaterView v-else-if="laterPage" />
        <MemoryView v-else-if="memoryPage" />
        <LibraryView v-else-if="libraryPage != null" :key="libraryPage" :project-id="libraryPage" />
        <ActivityView v-else-if="activityPage" />
        <AutomationsPage v-else-if="automationsPage != null" :key="`${automationsPage.projectId}-${automationsPage.automation}-${automationsPage.runs}-${automationsPage.run}`" :project-id="automationsPage.projectId" :automation="automationsPage.automation" :runs="automationsPage.runs" :run="automationsPage.run" class="min-h-0 min-w-0 flex-1" />
        <ArtifactPage v-else-if="artifactPage != null" :id="artifactPage" />
        <template v-else>
        <ThreadsView v-if="view === 'threads' && currentChannel" :key="'threads' + currentChannel.id" :channel-id="currentChannel.id" />
        <ThreadView v-else-if="view === 'full' && currentChannel" />
        <ForumView v-else-if="currentChannel?.kind === 'forum' && !(view === 'panel' && store.feed.thread)" :key="'forum' + currentChannel.id" :channel="currentChannel" />
        <main v-else class="flex min-h-0 min-w-0 flex-1 flex-col" :class="isPhone && view === 'panel' && store.feed.thread && 'hidden'">
          <template v-if="currentChannel">
            <header class="flex h-12 shrink-0 items-center gap-2.5 border-b border-border px-3 sm:px-4">
              <Button v-if="isPhone" variant="toolbar-icon" size="toolbar-lg" aria-label="Open menu" data-testid="phone-menu" @click="navOpen = true"><Menu :size="18" /></Button>
              <h2 class="m-0 flex items-center gap-1.5 text-[14px] font-medium whitespace-nowrap" data-testid="channel-title">
                <template v-if="currentChannel.kind === 'direct'">
                  <span class="flex shrink-0"><MemberAvatar v-for="(m, i) in directPeople(currentChannel).slice(0, 3)" :key="m.id" :member="m" size="xs" :class="i > 0 ? '-ml-1.5 ring-2 ring-panel-bg' : undefined" /></span>
                  <span class="truncate" data-testid="direct-title">{{ channelLabel(currentChannel.id) }}</span>
                </template>
                <template v-else>
                <Volume2 v-if="currentChannel.kind === 'voice'" :size="16" class="text-muted" aria-hidden="true" /><Lock v-else-if="currentChannel.isPrivate" :size="15" class="text-muted" aria-hidden="true" /><Hash v-else :size="16" class="text-muted" aria-hidden="true" />
                <span>{{ currentChannel.name }}</span>
                </template>
              </h2>
              <span v-if="currentChannel.kind === 'direct' && !isPhone" class="truncate text-[13px] text-muted" data-testid="direct-privacy">{{ directNote }}</span>
              <span v-else-if="currentChannel.topic && !isPhone" class="truncate text-[13px] text-muted" data-testid="channel-topic">{{ currentChannel.topic }}</span>
              <span class="ml-auto flex gap-0.5">
                <PinsButton v-if="currentChannel.kind !== 'voice'" :channel-id="currentChannel.id" />
                <Button v-if="currentChannel.kind !== 'voice'" variant="toolbar-icon" size="sm" class="h-7 gap-1.5 px-2 text-[13px] font-normal" data-testid="channel-threads" aria-label="Threads" title="All threads in this channel" @click="router.push(threadsPath(currentChannel.id))"><MessagesSquare :size="14" /><span class="max-sm:hidden">Threads</span></Button>
                <Button v-if="currentChannel.canManage" variant="toolbar-icon" size="sm" class="h-7 gap-1.5 px-2 text-[13px] font-normal" data-testid="channel-settings" aria-label="Channel settings" @click="openModal('channel-settings', { id: currentChannel.id })"><SettingsIcon :size="14" /><span class="max-sm:hidden">Settings</span></Button>
                <Button v-if="isPhone" variant="toolbar-icon" size="toolbar-lg" aria-label="Show members" data-testid="phone-members" @click="membersOpen = true"><Users :size="18" /></Button>
                <MembersButton v-else />
              </span>
            </header>
            <VoiceRoom v-if="currentChannel.kind === 'voice'" :channel-id="currentChannel.id" />
            <div v-else ref="scroller" class="thin-scrollbar min-h-0 flex-1 overflow-auto px-1.5 pt-2.5 pb-1.5" data-testid="feed">
              <EmptyState v-if="!posts.length && !outgoing.length && !store.loadingFeed" :icon="MessageSquareText" :title="`No posts in #${currentChannel.name} yet`" description="Say something to get it started." class="mt-10" />
              <PostItem v-for="p in posts" :key="p.id" :post="p" @open-thread="openT" />
              <OutgoingPost v-for="m in outgoing" :key="m.clientId" :message="m" :on-sent="opened" />
            </div>
            <Composer v-if="currentChannel.kind !== 'voice'" :placeholder="directAgent ? `Message ${directAgent.displayName}: each message starts a thread` : currentChannel.kind === 'direct' ? `Message ${channelLabel(currentChannel.id)}` : `Message #${currentChannel.name}`" :channel-id="currentChannel.id" :thread-id="null" @send="send">
              <template #under><p class="m-0 flex flex-wrap gap-x-4 gap-y-0.5 px-2 pt-1.5 text-[12.5px] text-muted"><span data-testid="composer-hint">{{ directAgent ? `Each message you send ${directAgent.displayName} is its own thread` : 'Mention an agent with @ to start a thread with it' }}</span>
                <!-- Automations: what watches this channel, so nobody is surprised when a post starts a thread by itself -->
                <span v-for="a in channelAutomations(currentChannel.id).filter(x => !x.form)" :key="a.id" class="inline-flex items-center gap-1" data-testid="composer-automation"><Zap :size="12" class="text-accent-text" aria-hidden="true" /><RouterLink :to="`/p/${a.projectId}/automations/${a.id}`" class="text-accent-text hover:underline">{{ a.displayName }}</RouterLink> {{ watchesLine(a) }}</span></p></template>
            </Composer>
          </template>
          <EmptyState v-else :icon="Hash" title="Pick a channel" description="Or create one with +." class="flex-1" />
        </main>

        <ResizeHandle v-if="panelShown && !isPhone" :panel="panelWidth" />
        <ThreadPanel v-if="panelShown" class="border-l border-border" :class="isPhone ? 'w-full' : 'w-(--thread-panel-w) shrink-0'" @close="closeT" />
        <ResizeHandle v-if="membersShown" :panel="membersWidth" />
        <MemberList v-if="membersShown" class="w-(--members-w) shrink-0 border-l border-border" />
        </template>
      </div>

      <template v-if="isPhone && membersOpen">
        <div class="fixed inset-0 z-40 bg-black/60" @click="membersOpen = false" />
        <MemberList class="fixed inset-y-0 right-0 z-50 w-[min(320px,calc(100%-40px))] border-l border-border" />
      </template>

      <NewMessage v-if="store.modal?.name === 'new-message'" />
      <ContinueThread v-if="store.modal?.name === 'continue-thread'" v-bind="store.modal.props" />
      <StatusDialog v-if="store.modal?.name === 'status'" />
      <AppDialog v-if="store.modal?.name === 'create-channel'" title="Create a channel" @close="closeModal"><CreateChannel /></AppDialog>
      <ChannelSettings v-if="store.modal?.name === 'channel-settings'" :channel-id="store.modal.props.id" />
      <InvitePeople v-if="store.modal?.name === 'invite-people'" />
      <EditAgent v-if="store.modal?.name === 'edit-agent'" :agent-id="store.modal.props.id" />
      <AgentActivity v-if="store.modal?.name === 'agent-activity'" :agent-id="store.modal.props.id" />
      <AppDialog v-if="store.modal?.name === 'new-project'" title="New project" wide @close="closeModal"><NewProject /></AppDialog>
      <AddAgentToProject v-if="store.modal?.name === 'add-agent-to-project'" :project-id="store.modal.props.projectId" />
      <ModelProviderDialog v-if="store.modal?.name === 'model-provider'" :id="store.modal.props?.id" />
    </div>
    </div>
  </TooltipProvider>
  <Toast />
</template>
