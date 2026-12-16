import { reactive } from 'vue'
import type { Router } from 'vue-router'
import { get, post } from './api'
import type { Post } from './types'
import { threadPath } from './threads'
import { avatarColor } from './avatarColors'
import { memberById, store } from './store'
import { side, drafts, type PendingSide, type ReplyDraft, type SideConversation, type SideRead } from './sideState'

export { side, type SideConversation, type SideRead, drafts, loadDrafts, type ReplyDraft, type DraftToPlace } from './sideState'

// Side conversations (Conversation): Talk privately on a post or a thread. The agents a person may talk to privately are the ones they could
// message directly (GET /direct/agents); the others are greyed out with the reason. Picking one opens a tab beside the thread (slice 3), where the
// first message is typed; sending it is the command (POST /threads/{id}/side-conversations). The tabs read the person's own side conversations
// about the thread (GET /threads/{id}/side-conversations); an agent's answer cites the posts it used, which open in the Thread tab.

/** One agent as /direct/agents says it: whether this person may message it directly, why not, and the projects of theirs it works in. */
export interface TalkableAgent { agentId: number; team: boolean; ownerId: number | null; mayMessage: boolean; why: string | null; projects: { id: number; name: string }[] }

/** What a side conversation is about: the thread, and the post in it it was started from (none: the whole thread). */
export interface SideAbout { threadId: number; postId: number | null; channelId: number }

export const loadTalkable = () => get<TalkableAgent[]>('/direct/agents').catch(() => [] as TalkableAgent[])

/** Where a team agent works for it: the thread's project when it's one of the agent's projects here, else its first. A personal agent: its own
 * direct message (no project). The server picks the same when it isn't told. */
export function projectFor(a: TalkableAgent, threadsProject: number | null): { id: number; name: string } | null {
  if (!a.team) return null
  return a.projects.find(p => p.id === threadsProject) ?? a.projects[0] ?? null
}

/** The line under an agent's name in the picker: whose it is, where it works, or (greyed out) why not. */
export function pickerLine(a: TalkableAgent, threadsProject: number | null): string {
  if (!a.mayMessage) return firstSentence(a.why ?? "You can't message it directly.")
  if (a.team) return `Team agent · works in ${projectFor(a, threadsProject)?.name ?? 'a project of yours'}`
  return a.ownerId === store.meId ? 'Your agent' : `${memberById(a.ownerId ?? 0)?.displayName ?? 'Someone'}'s agent`
}
const firstSentence = (s: string) => { const i = s.indexOf('. '); return i < 0 ? s : s.slice(0, i + 1) }

/** The agents to offer: those this person may message first, then the rest greyed out, each in name order. */
export const inPickerOrder = (agents: TalkableAgent[]) => [...agents].sort((a, b) =>
  Number(b.mayMessage) - Number(a.mayMessage) || (memberById(a.agentId)?.handle ?? '').localeCompare(memberById(b.agentId)?.handle ?? ''))

export interface Talked { channelId: number; threadId: number; postId: number; created: boolean }

/** Talk privately: the message goes to the agent in this person's direct message with it, about the thread (and post). */
export const talkPrivately = (about: SideAbout, agentId: number, text: string, projectId: number | null, clientId: string) =>
  post<Talked>(`/threads/${about.threadId}/side-conversations`, { agentId, postId: about.postId, body: text, projectId, clientId })

export const loadBeside = (threadId: number) => get<SideConversation[]>(`/threads/${threadId}/side-conversations`)

/** Under Direct messages: what the latest side conversation in each of this person's direct messages is about. */
export async function loadLatestSides() {
  try {
    const rows = await get<{ channelId: number; threadId: number; aboutThreadId: number; aboutTitle: string }[]>('/side-conversations')
    side.latest = Object.fromEntries(rows.map(r => [r.channelId, { threadId: r.threadId, aboutThreadId: r.aboutThreadId, aboutTitle: r.aboutTitle }]))
  } catch { /* signed out */ }
}

/** A cite in an agent's answer: the id of a post it read, as cowork_read_channel says to write it ("[post 221]"). A few spellings models use too. */
const CITE = /\[post[\s:#]*(\d+)\]/gi
/** Where a cite was, in the text that gets rendered: characters markdown and sanitising leave alone, which the chip then replaces. */
const MARK = /\uE000(\d+)\uE001/g

/** An answer's text with each cite marked where it stands (the sentence around it keeps reading), and the posts it cites, each once, in order. */
export function citesOf(body: string): { text: string; ids: number[] } {
  const ids: number[] = []
  const text = body.replace(CITE, (_m, id: string) => { const n = Number(id); if (!ids.includes(n)) ids.push(n); return `\uE000${n}\uE001` })
  return { text, ids }
}

/** The rendered answer with a chip where each cite was. `chip` gives a chip's own safe HTML. */
export const chipsInto = (html: string, chip: (id: number) => string) => html.replace(MARK, (_m, id: string) => chip(Number(id)))

const esc = (s: string) => s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;')
/** A cite as a chip, in place in the answer (side conversations, slice 3): who wrote the post and when, from the thread it's about; a button that
 * opens it (PostItem listens for clicks on [data-cite]). A post the page can't find says only its id. */
export function citeChip(id: number, threadId: number, who: (authorId: number) => { id: number; kind: string; displayName: string } | undefined, time: (at: number) => string): string {
  const t = aboutThread(threadId)
  const p = t && t !== 'gone' ? t.posts.find(x => x.id === id) : undefined
  const a = p ? who(p.authorId) : undefined
  const label = p ? `${a?.displayName ?? 'Someone'} · ${time(p.createdAt)}` : `post ${id}`
  const initials = (a?.displayName ?? '?').split(/\s+/).map(w => w[0]).slice(0, 2).join('').toUpperCase()
  const face = a ? `<span class="cite-face${a.kind === 'agent' ? ' agent' : ''}" style="background:${avatarColor(a.id)}" aria-hidden="true">${esc(initials)}</span>` : ''
  return `<button type="button" class="cite" data-cite="${id}" title="Open it in the thread">${face}${esc(label)}</button>`
}

/** The banner at the top of a side conversation: who sees it, and, when the agent isn't in the thread's channel, that it reads this one thread
 * because the person can (and, for a personal agent, where the thread's text goes). */
export function bannerOf(agent: string, channel: string, inChannel: boolean, personal: boolean): { lead: string; rest: string; outside: boolean } {
  if (inChannel) return { lead: `Only you and ${agent} see this.`, rest: `It's your direct message with ${agent}, about this thread. ${agent} reads the thread when it needs to; nothing here is posted there.`, outside: false }
  return {
    lead: `${agent} isn't in #${channel}.`,
    rest: `It may read this thread, and only this thread, because you can. It stops if you leave the channel.${personal ? ` The thread's text goes to your machine, where ${agent} runs.` : ''}`,
    outside: true,
  }
}

/** The reply box's chip in a side conversation: the post it's about until the first message is sent ("About fixer's message"), then the thread. */
export const aboutChip = (label: string | null, title: string) => label ? `About ${label} · ${title}` : `About ${title}`

/** Opens the tab for a new side conversation with this agent beside the thread (Talk privately's picker): its first message is typed there. */
export function startSide(threadId: number, pending: PendingSide) {
  if (side.threadId !== threadId) { side.threadId = threadId; side.list = [] }
  side.pending = pending
  side.tab = 'new'
  side.feed = null
}

/** Shows a tab beside the thread: the thread, or one of the side conversations (its pane loads its thread, then keeps it live while it shows). */
export function showTab(tab: 'thread' | 'new' | number) {
  side.tab = tab
  if (side.feed?.thread?.rootId !== tab) side.feed = null
}

/** Sends the first message of the side conversation not sent yet: it becomes a tab of its own. */
export async function sendFirst(about: SideAbout, text: string, clientId: string) {
  const p = side.pending
  if (!p) return
  const r = await talkPrivately(about, p.agentId, text, p.projectId, clientId)
  const listed = await loadBeside(about.threadId).catch(() => null)
  if (side.threadId !== about.threadId) return
  side.list = listed ?? [...side.list, { threadId: r.threadId, channelId: r.channelId, agentId: p.agentId, postId: p.postId, lastAt: Date.now(), agentInChannel: true, personal: false, newReplies: null, reads: [] }]
  side.pending = null
  showTab(r.threadId)
  void loadLatestSides()
}

/** Lights a post in the Thread tab for a moment (a cite, or "Open the thread" on the about card). */
export function flashPost(postId: number) {
  showTab('thread')
  let tries = 0
  const look = () => {
    const el = document.querySelector<HTMLElement>(`[data-testid=thread-panel] [data-post="${postId}"], [data-testid=thread-view] [data-post="${postId}"]`)
    if (!el) { if (++tries < 40) setTimeout(look, 50); return }
    document.querySelectorAll('[data-focused]').forEach(x => { x.removeAttribute('data-focused'); x.classList.remove('post-flash') })
    el.scrollIntoView({ block: 'center' }); el.setAttribute('data-focused', 'true'); el.classList.add('post-flash')
    setTimeout(() => el.classList.remove('post-flash'), 2500)
  }
  requestAnimationFrame(() => requestAnimationFrame(look))
}

/** The thread a side conversation is about, as far as this page knows it: the one open beside it, or read once from the server. */
export interface AboutThread { rootId: number; channelId: number; title: string; posts: Post[] }
const aboutRead = reactive<Record<number, AboutThread | 'reading' | 'gone'>>({})
export function aboutThread(id: number): AboutThread | 'gone' | null {
  const open = store.feed.thread
  if (open?.rootId === id) return { rootId: id, channelId: open.root.channelId, title: open.summary?.title || excerpt(open.root.body, 60), posts: [open.root, ...open.replies] }
  const known = aboutRead[id]
  if (known === undefined) {
    aboutRead[id] = 'reading'
    get<any>(`/threads/${id}`).then(t => { aboutRead[id] = { rootId: id, channelId: t.root.channelId, title: t.thread?.title || excerpt(t.root.body, 60), posts: [t.root, ...t.replies] } })
      .catch(() => { aboutRead[id] = 'gone' })      // the person can't see it any more
    return null
  }
  return known === 'reading' ? null : known
}
export function excerpt(s: string, n: number) { const one = s.replace(/\s+/g, ' ').trim(); return one.length > n ? one.slice(0, n - 1).trimEnd() + '…' : one }

/** What the side conversation a post is in is about: its first message's about (MessagePosted.about), from the thread on screen. */
export function aboutOf(p: Post): { threadId: number; postId: number | null } | null {
  if (p.threadId == null) return p.meta?.about ?? null
  const root = [side.feed?.thread, store.feed.thread].find(t => t?.rootId === p.threadId)?.root
  return root?.meta?.about ?? null
}

/** Opens a post of the thread a side conversation is about (a cite, or the about card's "Open the thread"): beside it, the Thread tab, lit; from
 * the direct message, the thread itself at that post. */
export function openAbout(router: Router, threadId: number, postId: number | null) {
  if (side.threadId === threadId && store.feed.thread?.rootId === threadId) { flashPost(postId ?? threadId); return }
  const t = aboutThread(threadId)
  if (t && t !== 'gone') router.push({ path: threadPath(t.channelId, threadId), query: { post: String(postId ?? threadId) } })
}

// Draft replies (slice 5): in a side conversation the agent may write a reply for this person's reply box in the thread it's about
// (cowork_draft_reply). Each draft is a card in the side conversation; "Put it in my reply box" puts its text in the thread's reply box, where
// they may change it and send it as themselves (an ordinary post, no mark). Every draft is kept, newest last: they pick the one they want.

/** Where each draft's card shows in its side conversation: under the agent's reply in the turn it was drafted in, if that's there; else after
 *  everything, in the order they were drafted. */
export function placeCards(list: ReplyDraft[], postIds: number[]): { under: Map<number, ReplyDraft[]>; after: ReplyDraft[] } {
  const shown = new Set(postIds), under = new Map<number, ReplyDraft[]>(), after: ReplyDraft[] = []
  for (const d of list) {
    if (d.postId != null && shown.has(d.postId)) under.set(d.postId, [...(under.get(d.postId) ?? []), d])
    else after.push(d)
  }
  return { under, after }
}

/** What the reply box holds once a draft is put in it. Empty, or still holding the draft put there last, untouched: the new draft. Anything
 *  they typed is never replaced: the draft goes above it. */
export function withDraft(current: string, lastPlaced: string | null, draft: string): string {
  if (!current.trim() || current === lastPlaced) return draft
  return `${draft}\n${current}`
}

/** "Put it in my reply box": the draft goes to the thread's reply box, and the thread shows. Beside the thread (its tab is open there), the
 *  Thread tab; from Direct messages, the thread itself, which opens on its Thread tab. */
export function putInReplyBox(router: Router, d: ReplyDraft) {
  if (!d.canReply || d.channelId == null) return
  drafts.toPlace = { draftId: d.id, agentId: d.agentId, channelId: d.channelId, threadId: d.threadId, text: d.text }
  drafts.placed[d.id] = 'placed'
  if (side.threadId === d.threadId) showTab('thread')
  if (store.feed.thread?.rootId !== d.threadId) router.push(threadPath(d.channelId, d.threadId))
}

/** The Thread tab's count while a side conversation shows (slice 4, "3 new"): the replies its agent hasn't read. Nothing while the thread shows,
 * before the agent has read it, or when it has read everything. */
export function newForTheThreadTab(): number | null {
  if (typeof side.tab !== 'number') return null
  const n = side.list.find(s => s.threadId === side.tab)?.newReplies
  return n ? n : null
}

/** The line in a side conversation each time its agent read the thread: the first time, the thread and how many posts; after that, how many new
 * replies ("researcher read 3 new replies since it last read"). */
export function readLine(handle: string, read: SideRead, title: string): { lead: string; bold: string; rest: string } {
  if (read.first) return { lead: `${handle} read the thread`, bold: title, rest: `(${read.posts} ${read.posts === 1 ? 'post' : 'posts'})` }
  return { lead: `${handle} read`, bold: `${read.posts} new ${read.posts === 1 ? 'reply' : 'replies'}`, rest: 'since it last read' }
}

/** A quiet line among a thread's replies, where its time falls. */
export interface TimedLine { at: number; key: string; lead: string; bold: string; rest: string }

/** Where lines go among a thread's replies, given when each part starts: before the first part that started after the line, or at the end. */
export function linesAt<L extends { at: number }>(starts: number[], lines: L[]): L[][] {
  const at: L[][] = Array.from({ length: starts.length + 1 }, () => [])
  for (const l of lines) {
    const i = starts.findIndex(s => s > l.at)
    at[i < 0 ? starts.length : i].push(l)
  }
  return at
}
