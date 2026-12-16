import { get, post } from './api'
import { memberById, store } from './store'

// Side conversations (Conversation, slice 1): Talk privately on a post or a thread. The agents a person may talk to privately are the ones they
// could message directly (GET /direct/agents); the others are greyed out with the reason. Picking one opens Talk privately, which sends the
// command (POST /threads/{id}/side-conversations) and opens the direct message's thread it started.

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
