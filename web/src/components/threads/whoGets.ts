// Who gets a reply in a thread (agents answer only when mentioned; mockups/cowork/agents-answer-when-mentioned.html): an agent gets it only if it
// mentions the agent, except in a direct message between one person and one agent. The line under the reply box says so while you type, and the
// box under a canvas, which is for the agent that made it, posts your words with the mention. Pure of the page, so testable.
import { turnIntoAgent } from '../../whiteboard/turnInto'
import type { Post, ThreadAgent } from '../../types'

/** The handles a text mentions, as the server reads them (Dispatcher.Mentions): lower case, each once. */
export const mentionsIn = (text: string): Set<string> =>
  new Set([...text.matchAll(/(?:^|[^\w@])@([a-zA-Z0-9][a-zA-Z0-9_-]*)/g)].map(m => m[1].toLowerCase()))

/** Whether these members are one person and one agent: their direct message, where every message is for the agent. */
export const personWithAgent = (members: { kind: string }[]) => members.length === 2 && members.some(m => m.kind === 'person') && members.some(m => m.kind === 'agent')

// what cowork_read_channel reads in a thread, and so what counts as a reply that's new (the server's SideConversations.ReadKinds)
const READ = new Set(['text', 'outcome', 'artifact', 'canvas'])
/** How many replies are new to an agent since its last turn in the thread, as its prompt will tell it; all of them for one that had none. */
export const newTo = (agentId: number, knowsUpTo: number | null | undefined, replies: Pick<Post, 'id' | 'authorId' | 'kind'>[]) =>
  replies.filter(r => r.id > (knowsUpTo ?? 0) && r.authorId !== agentId && READ.has(r.kind)).length

export interface WhoGets {
  /** the agents that get it, in the order the thread has them */
  agents: string[]
  /** what follows their names: "gets this, and is told 3 replies are new in the thread." */
  says: string
}
const names = (list: string[]) => list.length < 2 ? list.join('') : `${list.slice(0, -1).join(', ')} and ${list[list.length - 1]}`

/** Which agents get what's in the reply box, and what the line under it says of them; no agents: only people get it. */
export function whoGets(text: string, thread: ThreadAgent[], channel: { id: number; handle: string }[], replies: Pick<Post, 'id' | 'authorId' | 'kind'>[]): WhoGets {
  const said = mentionsIn(text)
  const here = thread.filter(a => said.has(a.handle.toLowerCase()))
  const joining = channel.filter(m => said.has(m.handle.toLowerCase()) && !thread.some(a => a.id === m.id))
  const all: { id: number; handle: string; knowsUpTo?: number | null; busy?: boolean; pausedBy?: string | null }[] = [...here, ...joining]
  if (!all.length) return { agents: [], says: '' }
  const one = all.length === 1, get = one ? 'gets this' : 'get this'
  // one that's working gets it when its turn ends (Deliveries); told how much is new only then, so no number yet
  const busy = all.filter(a => a.busy && !a.pausedBy)
  if (busy.length) return { agents: all.map(a => a.handle), says: busy.length < all.length ? `${get}, ${names(busy.map(a => a.handle))} when ${busy.length === 1 ? 'it finishes' : 'they finish'}.` : `${get} when ${one ? 'it finishes' : 'they finish'}.` }
  const fresh = all.map(a => newTo(a.id, a.knowsUpTo, replies)), most = Math.max(...fresh)
  const told = most === 0 ? '' : fresh.every(n => n === most) ? `, and ${one ? 'is' : 'are'} told ${most} ${most === 1 ? 'reply is' : 'replies are'} new in the thread` : ', and are told how many replies are new in the thread'
  return { agents: all.map(a => a.handle), says: `${get}${told}.` }
}

/** The agent the box under a canvas is for: the one that made it, if it's in the thread; else, as Turn into picks one, the thread's agent that
 *  last posted, or the first that joined. None when the thread has no agent. */
export const canvasAgent = <T extends { id: number; handle: string }>(madeBy: number, thread: T[], replies: { authorId: number }[]): T | null =>
  thread.find(a => a.id === madeBy) ?? turnIntoAgent(thread, replies)

/** What the box under a canvas posts: the words with the agent's mention, or as typed when they already mention an agent. */
export const canvasReply = (words: string, agent: { handle: string } | null, agents: { handle: string }[]): string => {
  const said = mentionsIn(words)
  return !agent || [agent, ...agents].some(a => said.has(a.handle.toLowerCase())) ? words : `@${agent.handle} ${words}`
}
