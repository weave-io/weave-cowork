import { reactive } from 'vue'
import type { Router } from 'vue-router'
import { ApiError, get } from './api'
import { avatarColor } from './avatarColors'
import { authorById, store } from './store'
import { aboutThread, lightPost, openAbout, side } from './sideConversations'
import { threadPath } from './threads'
import { formatTime } from '@/lib/format'

// Cites (Conversation): an agent points people to a post it used by writing the post's id, "[post 221]", as cowork_read_channel tells it to, in
// any thread. People see each cite as a chip that names who wrote the post and when, and opens it. The post may be in the thread on screen, in
// the thread a side conversation is about, or anywhere else the agent read; one this person can't see says only "post 221".

/** A cite in an agent's answer: the id of a post it read. A few spellings models use too. Not a markdown link's text ("[post 221](…)"). */
const CITE = /\[post[\s:#]*(\d+)\](?!\()/gi
/** Where a cite was, in the text that gets rendered: characters markdown and sanitising leave alone, which the chip then replaces. */
const MARK = /\uE000(\d+)\uE001/g

/** An answer's text with each cite marked where it stands (the sentence around it keeps reading), and the posts it cites, each once, in order. */
export function citesOf(body: string): { text: string; ids: number[] } {
  const ids: number[] = []
  const text = body.replace(CITE, (_m, id: string) => { const n = Number(id); if (!ids.includes(n)) ids.push(n); return `\uE000${n}\uE001` })
  return { text, ids }
}

/** The rendered answer with a chip where each cite was. `chip` gives a chip's own safe HTML. A code block keeps its text: it's code, not a cite. */
export const chipsInto = (html: string, chip: (id: number) => string) => html
  .replace(/<pre[\s>][\s\S]*?<\/pre>/g, block => block.replace(MARK, '[post $1]'))
  .replace(MARK, (_m, id: string) => chip(Number(id)))

/** What a chip needs of the post it names: where it is, who wrote it and when. Never what it says. */
export interface CitedPost { id: number; channelId: number; threadId: number | null; authorId: number; createdAt: number }

const asked = new Set<number>()
const answers = reactive<Record<number, CitedPost | null>>({})
/** The post a cite names, for this person: from what's on screen, else asked of the server once (GET /posts/{id}). null when they can't see it or
 *  it isn't there any more; undefined until that's known. `about`: the thread the side conversation the cite is in is about. */
export function citedPost(id: number, about: number | null): CitedPost | null | undefined {
  const t = about != null ? aboutThread(about) : undefined
  if (t === null) return undefined                  // that thread is being read
  const threads = [store.feed.thread, side.feed?.thread].flatMap(x => x ? [x.root, ...x.replies] : [])
  const here = [...(t && t !== 'gone' ? t.posts : []), ...threads, ...store.feed.posts].find(p => p.id === id)
  if (here) return here
  if (!asked.has(id)) {
    asked.add(id)
    get<CitedPost>(`/posts/${id}`).then(p => { answers[id] = p })
      .catch(e => { if (e instanceof ApiError && e.status === 404) answers[id] = null; else asked.delete(id) })     // anything else: asked again next time
  }
  return answers[id]
}

const esc = (s: string) => s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;')
/** A cite as a chip, in place in the answer: who wrote the post and when, a button that opens it (citeClicked). A post this person can't see, or
 *  that isn't known yet, says only its id and opens nothing. */
export function citeChip(id: number, post: CitedPost | null | undefined): string {
  if (!post) return `<span class="cite cite-unknown"${post === null ? ` title="This post isn't there any more, or you can't see it"` : ''}>post ${id}</span>`
  const a = authorById(post.authorId)
  const initials = (a?.displayName ?? '?').split(/\s+/).map(w => w[0]).slice(0, 2).join('').toUpperCase()
  const face = a ? `<span class="cite-face${a.kind === 'agent' ? ' agent' : ''}" style="background:${avatarColor(a.id)}" aria-hidden="true">${esc(initials)}</span>` : ''
  return `<button type="button" class="cite" data-cite="${id}" title="Open this post">${face}${esc(`${a?.displayName ?? 'Someone'} · ${formatTime(post.createdAt)}`)}</button>`
}

/** An agent's text as `render` makes it, with its cites as chips. */
export const renderCites = (body: string, about: number | null, render: (text: string) => string) =>
  chipsInto(render(citesOf(body).text), id => citeChip(id, citedPost(id, about)))

/** A click in an agent's text: on a cite's chip, opens the post it names. In the thread a side conversation is about, there; on screen beside the
 *  answer, it's scrolled to and lit; else its thread or channel opens at it. */
export function citeClicked(e: MouseEvent, router: Router, about: number | null) {
  const chip = (e.target as HTMLElement | null)?.closest<HTMLElement>('[data-cite]')
  if (!chip) return
  const id = Number(chip.dataset.cite), post = citedPost(id, about)
  if (!post) return
  if (about != null && (post.threadId ?? post.id) === about) { openAbout(router, about, id); return }
  const here = chip.closest('[data-testid=side-conversation], [data-testid=thread-panel], [data-testid=thread-view], [data-testid=feed]')?.querySelector<HTMLElement>(`[data-post="${id}"]`)
  if (here) { lightPost(here); return }
  router.push({ path: post.threadId != null ? threadPath(post.channelId, post.threadId) : `/c/${post.channelId}`, query: { post: String(id) } })
}
