import { reactive, computed } from 'vue'
import type { ServerVersion } from './version'
import type { UpdateTrouble } from './updates'
import * as signalR from '@microsoft/signalr'
import { get, post, ApiError } from './api'
import { applyEvent } from './reducer'
import type { Author, Channel, ChannelThreads, FeedState, Member, LibraryAuthor, PoolNotice, Post, Project, ServiceAuthor, ThreadState, ThreadSummary } from './types'
import { loadSaved, loadScheduled } from './later'
import { loadFolded, patchSummary, toggleFolded } from './threads'
import { artifactPostArrived, canvas } from './artifacts'
import { connectPresence, followMeArrived, presenceArrived, presenceReconnected } from './presence'
import { connectDocuments, documentUpdateArrived, documentsReconnected } from './documents'
import { toast } from './toast'
import { canvasArrived, loadCanvas, loadCanvasKinds, loadCanvasServices, type CanvasUpdate } from './canvases'
import { workspaceTouched } from './workspace-canvases'
import { clearOutgoing, settle, whenSent } from './sending'
import { loadDrafts, loadSideFeed, side } from './sideState'
import type { PrivateLine } from './refusals'
import type { AutomationAuthor } from './automations'

export const store = reactive({
  phase: 'loading' as 'loading' | 'setup' | 'signin' | 'app',
  serverName: '',
  /** the server's own emoji (slice 12), each at /api/emoji/{name} */
  customEmoji: [] as string[],
  /** which version of CoWork the server runs (version.ts); null until the bootstrap */
  serverVersion: null as ServerVersion | null,
  /** How people sign in here: whether the server has a single sign-on provider, and whether it is a server from before one whose accounts had passwords. */
  auth: { sso: true, passwordAccounts: false },
  meId: 0,
  isAdmin: false,
  /** admins: pools offline, none online, threads waiting for one (the bar across the app and the dot on Settings) */
  pools: null as PoolNotice | null,
  /** admins, while updates are failing: since when, which version still runs, how many tries (the bar across the app and the server menu's dot) */
  updates: null as UpdateTrouble | null,
  /** goes up when the updater reported something new (updates-changed), so an open Updates dialog asks again */
  updatesVersion: 0,
  members: [] as Member[],
  /** services such as checkout-app CI (Identity): not members, but the authors of their posts, with the channels they may post in */
  services: [] as ServiceAuthor[],
  /** automations (Automations) in projects this person sees: not members, but the authors of what they post, with what they watch */
  automations: [] as AutomationAuthor[],
  /** goes up when a run starts, takes a step or ends (automations-changed), so Runs and a run's page ask again */
  automationsVersion: 0,
  /** the projects this person sees whose library is on (Library): each has Library in the sidebar */
  libraries: [] as number[],
  /** projects' libraries (Library): the authors of filing rounds' openings */
  libraryAuthors: [] as LibraryAuthor[],
  /** goes up when a memory layer this person may see changes (memory-changed), so the memory page and "What it started with" ask again */
  memoryVersion: 0,
  channels: [] as Channel[],
  projects: [] as Project[],
  feed: { channelId: null, posts: [], thread: null } as FeedState,
  loadingFeed: false,
  voice: { enabled: false, url: null as string | null },
  voicePresence: {} as Record<number, number[]>,
  live: false,
  /** the last event position this browser has seen: a reconnect asks for everything after it */
  position: 0,
  modal: null as null | { name: string; props?: any },
  /** unread messages per channel and mentions not yet seen: from the server's `unread` projection */
  unread: { channels: {} as Record<string, number>, mentions: 0, mentionsIn: {} as Record<string, number>, requests: 0, asks: 0, reminders: 0, later: 0, notSent: 0, nextReminderAt: null as number | null },
  /** the open channel's private lines: under this person's own posts, where an agent they mentioned didn't take it (refusals.ts) */
  privateLines: [] as PrivateLine[],
  /** counts up when the server says a projection moved, so an open screen asks again */
  viewsVersion: 0,
  /** goes up when an admin installs or removes a canvas package, or a lead turns one on or off (canvas-kinds-changed) */
  canvasKindsVersion: 0,
  /** the channel list's threads, per channel: the most recently active ones that belong there and how many the channel has (brief 8) */
  threadList: {} as Record<number, { total: number; threads: ThreadSummary[]; archived: number }>,
  /** counts up whenever any thread changes, so All threads asks again */
  threadsVersion: 0,
  /** channels whose threads are folded away in the list (remembered in this browser) */
  folded: loadFolded() as number[],
})

// a message the server has confirmed goes into the conversation at once (its live copy may come before or after: it lands once)
whenSent(p => { applyEvent(store.feed, 'post-created', p); if (side.feed) applyEvent(side.feed, 'post-created', p) })

export const foldThreads = (channelId: number) => { store.folded = toggleFolded(store.folded, channelId) }

/** The channel list's threads. Asked for again (shortly, once for a burst) whenever a thread changes or a view moves (unread counts). */
let threadListTimer: ReturnType<typeof setTimeout> | null = null
export async function loadThreadList() {
  try {
    const list: ChannelThreads[] = await get('/thread-list')
    store.threadList = Object.fromEntries(list.map(c => [c.channelId, { total: c.total, threads: c.threads, archived: c.archived ?? 0 }]))
  } catch { /* signed out, or offline: the next change asks again */ }
}
function scheduleThreadList() {
  store.threadsVersion++
  if (threadListTimer) return
  threadListTimer = setTimeout(() => { threadListTimer = null; loadThreadList() }, 150)
}
/** A thread's live update: the list shows its new title and status at once, and asks for the list again (order, what belongs in it). */
function threadChanged(p: any) {
  if (p?.thread) {
    const c = store.threadList[p.thread.channelId]
    if (c) patchSummary(c.threads, p.thread as ThreadSummary)
  }
  scheduleThreadList()
}

/** The person has read the thread they are looking at, up to its last reply (one event, and only if something is new). */
let threadReadTimer: ReturnType<typeof setTimeout> | null = null
export function markThreadRead(rootId: number | null) {
  if (rootId == null || document.visibilityState === 'hidden') return
  if (threadReadTimer) clearTimeout(threadReadTimer)
  threadReadTimer = setTimeout(async () => { threadReadTimer = null; try { await post(`/threads/${rootId}/read`); await loadThreadList() } catch { /* try again on the next reply */ } }, 250)
}

export const memberById = (id: number) => store.members.find(m => m.id === id)
export const serviceById = (id: number) => store.services.find(s => s.id === id)
export const automationById = (id: number) => store.automations.find(a => a.id === id)
/** Who wrote a post: a member, or a service or an automation (neither is ever a member). */
export const authorById = (id: number): Author | undefined => memberById(id) ?? serviceById(id) ?? automationById(id) ?? store.libraryAuthors.find(l => l.id === id)
/** The automations that are on and watch a channel, for the line under its composer and its member list. */
export const channelAutomations = (channelId: number | null | undefined) => {
  const project = store.channels.find(c => c.id === channelId)?.projectId ?? null
  // channel 0: anywhere in its project (a reaction, a resolved thread, an ask that waits)
  return store.automations.filter(a => a.state === 'on' && channelId != null && (a.channelId === channelId || a.channelId === 0 && project === a.projectId))
}
/** The services that may post in a channel, for its member list ("Services — 1 · posts only"). */
export const channelServices = (channelId: number | null | undefined) => store.services.filter(s => !s.removed && channelId != null && s.channelIds.includes(channelId))
export const me = computed(() => memberById(store.meId))
export const currentChannel = computed(() => store.channels.find(c => c.id === store.feed.channelId) ?? null)
/** The others in a direct or group message, the person looking left out. */
export const directPeople = (c: { memberIds: number[] }) => c.memberIds.filter(id => id !== store.meId).map(id => memberById(id)).filter((m): m is Member => !!m)
/** A conversation's name as people read it: "#checkout-app", or for a direct message the others' names ("Sam Okafor", "Sam Okafor and Priya Nair"). */
export function channelLabel(channelId: number | null | undefined, fallback?: string | null): string {
  const c = store.channels.find(x => x.id === channelId)
  if (c?.kind === 'direct') {
    const names = directPeople(c).map(m => m.displayName)
    return names.length <= 1 ? names.join('') || 'yourself' : `${names.slice(0, -1).join(', ')} and ${names[names.length - 1]}`
  }
  return `#${c?.name ?? fallback ?? ''}`
}
export const handles = computed(() => new Set(store.members.filter(m => !m.removed).map(m => m.handle.toLowerCase())))

let unreadTimer: ReturnType<typeof setTimeout> | null = null
let reminderTimer: ReturnType<typeof setTimeout> | null = null
export async function loadUnread() {
  try { store.unread = await get('/unread') } catch { return /* signed out */ }
  // a reminder that comes due counts from then: look again when the next one is due (no event says so; it's the clock)
  if (reminderTimer) { clearTimeout(reminderTimer); reminderTimer = null }
  const next = store.unread.nextReminderAt
  if (next) reminderTimer = setTimeout(() => { reminderTimer = null; loadUnread() }, Math.min(Math.max(next - Date.now() + 500, 500), 2 ** 31 - 1))
}
/** Tell the server the person has read the channel they are looking at (it writes one event, and only if something is new). */
let readTimer: ReturnType<typeof setTimeout> | null = null
export function markRead(channelId: number | null) {
  if (channelId == null || document.visibilityState === 'hidden') return
  if (readTimer) clearTimeout(readTimer)
  readTimer = setTimeout(async () => { readTimer = null; try { await post(`/channels/${channelId}/read`); await loadUnread() } catch { /* try again on the next change */ } }, 250)
}

export function openModal(name: string, props?: any) { store.modal = { name, props } }
export function closeModal() { store.modal = null }

export async function init() {
  const st = await get('/setup/status')
  store.serverName = st.serverName ?? ''
  store.auth = { sso: !!st.sso, passwordAccounts: !!st.passwordAccounts }
  if (st.needsSetup) { store.phase = 'setup'; return }
  try { store.position = (await loadBootstrap()).position ?? 0; store.phase = 'app'; startHub(); loadThreadList(); loadSaved(); loadScheduled() }
  catch (e) { if (e instanceof ApiError && e.status === 401) store.phase = 'signin'; else throw e }
}

export async function loadBootstrap() {
  const b = await get('/bootstrap')
  store.serverName = b.server.name
  store.serverVersion = b.server.version ?? null
  store.meId = b.meId
  store.isAdmin = b.isAdmin
  store.pools = b.pools ?? null
  store.updates = b.updates ?? null
  store.members = b.members
  store.services = (b.services ?? []).map((s: { id: number; name: string; removed: boolean; channelIds: number[] }) =>
    ({ id: s.id, kind: 'service' as const, displayName: s.name, removed: s.removed, channelIds: s.channelIds }))
  store.automations = (b.automations ?? []).map((a: { id: number; name: string; projectId: number; channelId: number | null; state: 'on' | 'off' | 'draft' | 'paused'; agentIds: number[]; form?: AutomationAuthor['form']; kind?: AutomationAuthor['trigger']; emoji?: string | null }) =>
    ({ id: a.id, kind: 'automation' as const, displayName: a.name, removed: false, projectId: a.projectId, channelId: a.channelId, state: a.state, agentIds: a.agentIds, form: a.form ?? null, trigger: a.kind, emoji: a.emoji ?? null }))
  store.channels = b.channels
  store.customEmoji = b.customEmoji ?? []
  store.projects = b.projects ?? []
  store.libraries = b.libraries ?? []
  store.libraryAuthors = (b.libraryAuthors ?? []).map((l: { id: number; projectId: number; name: string }) => ({ id: l.id, kind: 'library' as const, displayName: l.name, removed: false, projectId: l.projectId }))
  store.voice = b.voice ?? { enabled: false, url: null }
  store.voicePresence = b.voicePresence ?? {}
  return b
}

export async function signedIn() {
  store.position = (await loadBootstrap()).position ?? 0
  store.phase = 'app'
  startHub()
  loadThreadList()
}

/** voice.ts registers this so signing out leaves the room first */
export let leaveVoiceHook: (() => Promise<void>) | null = null
export const setLeaveVoiceHook = (f: () => Promise<void>) => { leaveVoiceHook = f }

export async function signOut() {
  await leaveVoiceHook?.()
  await post('/auth/logout')
  await hub?.stop(); hub = null
  store.phase = 'signin'
  store.feed = { channelId: null, posts: [], thread: null }
  store.members = []; store.channels = []; store.projects = []; store.libraries = []; store.libraryAuthors = []; store.threadList = {}
  clearOutgoing()
}

export async function openChannel(id: number | null) {
  if (id === store.feed.channelId) return
  store.feed = { channelId: id, posts: [], thread: null }
  store.privateLines = []
  if (id == null) return
  loadPrivateLines()
  store.loadingFeed = true
  try {
    const posts: Post[] = await get(`/channels/${id}/posts`)
    if (store.feed.channelId === id) store.feed.posts = posts
    hub?.invoke('Subscribe', id).catch(() => {})
  } finally { store.loadingFeed = false }
}

/** The private lines under this person's posts in the open channel. Asked for again whenever the server's views move. */
export async function loadPrivateLines() {
  const id = store.feed.channelId
  if (id == null) return
  try { const lines: PrivateLine[] = await get(`/channels/${id}/private-lines`); if (store.feed.channelId === id) store.privateLines = lines } catch { /* signed out, or the channel went */ }
}

export async function openThread(rootId: number | null) {
  if (rootId == null) { store.feed.thread = null; return }
  if (store.feed.thread?.rootId === rootId) return
  const t = await get(`/threads/${rootId}`)
  if (store.feed.thread?.rootId === rootId) return
  store.feed.thread = { rootId, root: t.root, replies: t.replies, agents: t.agents, startedBy: t.startedBy, summary: t.thread ?? null, canRename: !!t.canRename, canArchive: !!t.canArchive, canGoOffTheRecord: !!t.canGoOffTheRecord } as ThreadState
}

async function reloadFeed() {
  const id = store.feed.channelId, tid = store.feed.thread?.rootId ?? null
  store.position = (await loadBootstrap()).position ?? store.position
  store.feed.channelId = null; store.feed.thread = null
  if (id != null && store.channels.some(c => c.id === id)) { await openChannel(id); await openThread(tid) }
  if (side.feed?.thread && side.feed.channelId != null) await loadSideFeed(side.feed.thread.rootId, side.feed.channelId).catch(() => {})
}

let hub: signalR.HubConnection | null = null
const onReconnect: Array<() => void> = []
/** Call a hub method (used by voice to report joins and leaves). */
export const hubInvoke = (method: string, ...args: unknown[]) => hub ? hub.invoke(method, ...args) : Promise.reject(new Error('not connected'))
export const afterReconnect = (f: () => void) => { onReconnect.push(f) }
let pending: ReturnType<typeof setTimeout> | null = null

// Live messages that arrive while a reconnect is catching up wait, so they land after what was missed
let catchingUp = false
const held: Array<[string, any]> = []
function applyLive(evt: string, p: any) {
  if (catchingUp) { held.push([evt, p]); return }
  if (typeof p?.at === 'number' && p.at > store.position) store.position = p.at
  if (evt === 'post-created') settle(p)          // one of this browser's outgoing messages, now the server's post
  applyEvent(store.feed, evt, p)
  if (side.feed) applyEvent(side.feed, evt, p)      // the side conversation beside the thread (a thread in a direct message) is live too
  if (evt === 'thread-updated') threadChanged(p)
  // an artifact's card: a new version reaches whoever shows it
  if ((evt === 'post-created' || evt === 'post-updated') && p?.kind === 'artifact') artifactPostArrived(p as Post)
  // a canvas in a thread changed: whoever shows it gets it again, and one new for whoever started the thread opens by itself for them
  if (evt === 'canvas-updated') canvasArrived(p as CanvasUpdate, store.meId)
}

/** Once the hub connects, and again after each reconnect: ask for everything after the last position seen, and apply it as if it had arrived live. */
export async function catchUp() {
  if (!hub || catchingUp) return
  catchingUp = true
  try {
    const r = await hub.invoke('CatchUp', store.position)
    if (r.truncated) { await reloadFeed(); store.position = r.head; return }     // too far behind (or the server was reset): show it afresh
    for (const m of r.messages) {
      if (m.name === 'canvas-updated') { canvasArrived(m.payload as CanvasUpdate, store.meId); continue }      // never new any more: nothing opens by itself
      if (m.name === 'post-created' || m.name === 'post-upsert') settle(m.payload)
      applyEvent(store.feed, m.name, m.payload)
      if (side.feed) applyEvent(side.feed, m.name, m.payload)
    }
    if (r.messages.some((m: any) => m.name === 'thread-updated')) scheduleThreadList()
    if (r.head > store.position) store.position = r.head
  } finally {
    catchingUp = false
    for (const [evt, p] of held.splice(0)) applyLive(evt, p)
  }
}

function startHub() {
  if (hub) return
  // never gives up: a laptop that sleeps for an hour should come back to a live page
  hub = new signalR.HubConnectionBuilder().withUrl('/hubs/app')
    .withAutomaticReconnect({ nextRetryDelayInMilliseconds: c => [0, 1000, 3000, 5000][c.previousRetryCount] ?? 10000 }).build()
  void loadCanvasKinds()             // the canvas kinds this server has: frame kinds are declared from them
  for (const evt of ['post-created', 'post-updated', 'post-deleted', 'post-delta', 'thread-updated', 'canvas-updated'])
    hub.on(evt, (p: any) => applyLive(evt, p))
  connectPresence((method, ...args) => hubInvoke(method, ...args))
  connectDocuments((method, ...args) => hubInvoke(method, ...args))
  hub.on('canvas-update', (p: { canvasId: number; update: string; step?: string | null }) => {
    documentUpdateArrived(p)                                           // someone else's change to a shared document
    if (p.step) void loadCanvas(p.canvasId, null, true)                // an agent's step on a whiteboard, or its undo: the board's bar and its parts' words
  })
  hub.on('canvas-presence', (p: any) => presenceArrived(p))            // who is where in a thread's canvases (never stored)
  hub.on('follow-me', (p: { threadId: number; memberId: number; on: boolean }) => {
    const showing = canvas.host === p.threadId && canvas.threadId === p.threadId && canvas.tabs.length ? p.threadId : null
    const name = memberById(p.memberId)?.displayName.split(' ')[0] ?? 'Someone'
    const did = followMeArrived(p, showing)
    if (did === 'following') toast(`${name} brought everyone here. Press Esc to stop following.`)
    if (did === 'released') toast(`${name} stopped bringing everyone here`)
  })
  hub.on('voice-presence', (p: { channelId: number; memberIds: number[] }) => { store.voicePresence = { ...store.voicePresence, [p.channelId]: p.memberIds } })
  hub.on('views-changed', () => {
    store.viewsVersion++
    scheduleThreadList()             // unread replies in threads moved
    if (unreadTimer) return
    unreadTimer = setTimeout(() => { unreadTimer = null; loadUnread(); loadPrivateLines(); loadSaved() }, 120)
  })
  hub.on('canvas-live', (p: { id: number }) => workspaceTouched(p))       // an agent worked in a thread: its workspace canvases ask again
  hub.on('canvas-kinds-changed', () => { store.canvasKindsVersion++; void loadCanvasKinds(); void loadCanvasServices() })
  hub.on('draft-reply', (p: { sideThreadId: number }) => { void loadDrafts(p.sideThreadId) })   // an agent drafted a reply for this person (only they hear it)
  hub.on('memory-changed', () => { store.memoryVersion++ })             // a memory was saved, edited, forgotten or brought back in a layer this person sees
  hub.on('automations-changed', () => { store.automationsVersion++ })     // a run started, took a step or ended: Runs and the list ask again
  hub.on('updates-changed', () => { store.updatesVersion++; loadBootstrap().catch(() => {}) })   // the updater reported: the bar and Updates
  hub.on('bootstrap-changed', () => {
    if (pending) return
    pending = setTimeout(async () => { pending = null; try { await loadBootstrap(); scheduleThreadList() } catch { /* signed out */ } }, 120)
  })
  hub.onreconnected(() => {
    store.live = true
    catchingUp = false
    catchUp().catch(() => reloadFeed().catch(() => {}))
    loadBootstrap().catch(() => {})
    loadUnread()
    loadThreadList()
    for (const f of onReconnect) f()
    void presenceReconnected()
    documentsReconnected()
  })
  hub.onreconnecting(() => { store.live = false })
  hub.onclose(() => { store.live = false })
  // what the page read first (the bootstrap, then a channel's posts or a thread) came before this connection heard any channel: whatever
  // happened in between reaches it only by asking, from the bootstrap's position, as after a reconnect
  hub.start().then(() => { store.live = true; loadUnread(); catchUp().catch(() => reloadFeed().catch(() => {})) }).catch(() => { store.live = false })
}

/** Who is in a channel: a public channel outside any project includes every person plus the agents added; one inside a project, the project's
 *  people and agents (the server sends them as its members); a private one only those added. */
export function channelMembers(ch: Channel | null): Member[] {
  if (!ch) return []
  const open = !ch.isPrivate && ch.projectId == null
  return store.members.filter(m => !m.removed && (m.kind === 'person' && open || ch.memberIds.includes(m.id)))
}
export const projectById = (id: number | null | undefined) => store.projects.find(p => p.id === id)
