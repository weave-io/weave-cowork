import type { AutomationAuthor, ThreadAutomation } from './automations'
export interface Member {
  id: number; kind: 'person' | 'agent'; handle: string; displayName: string; removed: boolean
  role: 'admin' | 'member' | null; ownerId: number | null; about: string | null; online: boolean
  harnessCommand: string[] | null; agentFolder: string | null; runnerHost: string | null; connected: boolean
  /** agents: 'runner' (a personal agent: its owner's runner on their machine) or 'pool' (a team agent: a sandbox per thread on a pool); stored names */
  placement?: 'runner' | 'pool' | null; image?: string | null; model?: string | null
  /** a person's status (slice 12), while it lasts */
  personStatus?: { emoji: string | null; text: string; until: number | null } | null
}
/** A service such as checkout-app CI (Identity): a caller that is neither a person nor an agent. It posts in the channels an admin named and
 *  nothing else; it isn't a member, so it is never in member lists, @-autocomplete or grants. The web app needs it to show its posts. */
export interface ServiceAuthor { id: number; kind: 'service'; displayName: string; removed: boolean; channelIds: number[] }
/** Who wrote a post: a member (a person or an agent), a service, or an automation (Automations: what a lead's automation posts). */
/** A project's library (Library): not a member, but the author of its filing rounds' openings. */
export interface LibraryAuthor { id: number; kind: 'library'; displayName: string; removed: boolean; projectId: number }
export type Author = Member | ServiceAuthor | AutomationAuthor | LibraryAuthor
export interface Channel {
  id: number; name: string; kind: 'text' | 'voice' | 'direct' | 'forum' | 'library';
  /** a forum (slice 11): its tags, and the agent that answers every new post first */
  tags?: string[] | null; answeredBy?: number | null; topic: string; isPrivate: boolean; creatorId: number; memberIds: number[]; canManage: boolean
  /** the project the channel is in, or null outside any project */
  projectId: number | null
}
/** A project the person may see: it holds channels and owns its repositories and folders, people and agents. */
export interface Project { id: number; name: string; about: string; role: 'lead' | 'member' | null; canEdit: boolean }
/** An agent's boundary in a project, in sentences the server computed from what it enforces. */
export interface BoundaryLine { key: string; label: string; text: string }
export interface Boundary {
  project: { id: number; name: string }
  agent: { id: number; handle: string; displayName: string; about: string; ownerId: number; ownerName: string; runnerHost: string | null; online: boolean; harnessCommand: string[] }
  takesWorkFrom: 'owner' | 'members'; inProject: boolean; sandboxed: boolean; lines: BoundaryLine[]; warning: string
  /** a team agent's boundary: what its sandbox means, said once */
  note?: string
}
export interface Post {
  id: number; channelId: number; threadId: number | null; authorId: number; body: string
  kind: 'text' | 'tool' | 'ask' | 'notice' | 'sandbox' | 'outcome' | 'artifact' | 'canvas' | 'approval' | 'memory'; meta: any; streaming: boolean; createdAt: number
  replyCount: number; hasThread: boolean; threadAgents?: string[] | null
  /** a thread's root: where its work stands */
  threadStatus?: ThreadStatus | null
  /** a thread's root: the thread's title (its name, its outcome's, or the first words of its opening post) */
  threadTitle?: string | null
  /** a thread's root: the automation whose run started the thread, its run and who answers for it */
  threadAutomation?: ThreadAutomation | null
  /** the position of the last event that changed this post: of two copies, the higher one is newer */
  position?: number
  /** the id its author's browser gave it before sending it (sending.ts): the same post however often it was sent */
  clientId?: string | null
  /** the reply that ends a team agent's turn: which harness answered, with which model, and what the turn used through the gateway */
  turnUsage?: TurnUsage | null
  /** each emoji once, in the order it was first added, with who added it (an agent's 👀: it took the work) */
  reactions?: Reaction[]
  /** when its author last edited it (its versions: GET /api/posts/{id}/history) */
  editedAt?: number | null
  /** who pinned it to its channel, if anyone */
  pinnedBy?: number | null
}
export interface Reaction { emoji: string; memberIds: number[] }
export interface TurnUsage { harness: string | null; model: string | null; tokens: number }
export interface ThreadStatus { state: 'starting' | 'working' | 'waiting' | 'done' | 'lost' | 'archived'; waitingForId: number | null; waitingFor: string | null; outcome: string | null; outcomePostId: number | null }
export interface ThreadAgent {
  id: number; handle: string; displayName: string; online: boolean; busy: boolean; queued: number
  harnessCommand: string[]; runnerHost: string | null; ownerId: number
  /** where the thread's work happens, as the agent's runner reported it */
  workspace?: { place: 'worktree' | 'folder' | 'scratch' | 'agent' | 'sandbox'; branch: string | null; host: string | null; sandboxed: boolean } | null
  placement?: 'runner' | 'pool'
  /** a team agent's sandbox for this thread: its state and its pool */
  sandbox?: { state: SandboxState; pool: string | null; starts: number; poolOfflineSince?: number | null } | null
  /** the posts (replies) still waiting for this agent in the thread */
  queuedPosts?: number[]
  /** the thread's last post when this agent's last turn in it started (null: it had none): what came after is new to it */
  knowsUpTo?: number | null
  /** Pause all agents: who paused this thread's project */
  pausedBy?: string | null
  /** what a team agent's thread has used through the gateway */
  usage?: { calls: number; tokens: number; cost: number | null } | null
  /** what a team agent may reach in this task (Connections): its access, and the project's standing access */
  access?: AccessItem[] | null
}
/** One resource a task may reach, or asked for: a repository, at read or write, and why. */
export interface AccessItem {
  resource: string; level: 'read' | 'write'
  state: 'standing' | 'granted' | 'asking' | 'refused' | 'ended'
  /** granted: standing or asked; refused: denied, unreachable or ended */
  because: string | null; scope: 'task' | 'project' | null; why: string | null
  /** who decided, and when; whom it waits for; which connection ("Lumen Labs' GitHub") */
  by: string | null; at: number | null; waitingFor: string | null; through: string | null
  endedBecause?: 'resolved' | 'disconnected' | null
  /** the branches it pushed through the git proxy, and for whom: "pushed cowork/482 at a1b2c3d, asked by Rosa" */
  pushed?: string[] | null
  /** the connection kind's group: a repository host's (a repository) or a tool's (Linear · Checkout team) */
  group?: 'repository-host' | 'tool' | string
}
export type SandboxState = 'waiting' | 'starting' | 'resuming' | 'running' | 'suspending' | 'suspended' | 'failed' | 'deleted' | 'deleting' | 'kept' | 'offline' | 'lost'
/** One row of a sandbox's starting card, as the server wrote it. Text between backticks is code. */
export interface SandboxStep { key: 'pool' | 'container' | 'workspace' | 'harness'; state: 'todo' | 'waiting' | 'running' | 'done' | 'failed' | 'warn'; text: string; secs?: number }
/** What admins are told about pools (null for everyone else): pools offline past the grace period, whether none is online, threads waiting. */
export interface PoolNotice { offline: { id: number; name: string; since: number }[]; noneOnline: boolean; since: number | null; waitingThreads: number; waitingFor: string | null }
export interface ThreadState {
  rootId: number; root: Post; replies: Post[]; agents: ThreadAgent[]; startedBy: number
  /** the thread as the channel list shows it (title, agents, status, last activity); null for a post nobody has replied to yet */
  summary?: ThreadSummary | null
  /** whether this person may rename it: they started it, wrote in it or own an agent in it, or they're an admin */
  canRename?: boolean
  /** whether this person may archive it: they started it, they answer for one of its agents, or they lead its project */
  canArchive?: boolean
  /** whether this person may take it off the record, or back on: they started it, or they lead its project (memory, slice 3) */
  canGoOffTheRecord?: boolean
}
/** A thread's end: when, by whom (null: CoWork) and why ('person'; the timers' 'done' and 'quiet'); for a timer, after how long in seconds (its
 * rule's time). */
export interface ThreadArchived { at: number; by: number | null; why: 'person' | 'done' | 'quiet' | string; after?: number | null }
/** A thread as the channel list and All threads show it. `unread` is this person's own (0 where the server can't know whose it is). */
export interface ThreadSummary {
  rootId: number; channelId: number; title: string; titleFrom: 'outcome' | 'renamed' | 'words'; startedBy: number
  agents: { id: number; handle: string; displayName: string }[]
  status: ThreadStatus | null; lastAt: number; createdAt: number; replies: number; resolvedAt: number | null; unread: number
  /** a forum post's tags */
  tags?: string[] | null
  /** its end, once it's archived: it leaves the list for Archived and takes no more posts */
  archived?: ThreadArchived | null
  /** a done thread's: when it is archived unless someone replies */
  archivesAt?: number | null
  /** off the record: memory is off for it, since when and by whom; agents keep nothing new from it (memory, slice 3) */
  offTheRecord?: { at: number; by: number } | null
  /** the archived thread this one continues (Continue in a new thread), as its card quotes it */
  continues?: ThreadContinues | null
  /** an archived thread's: the threads that continue it */
  continuedIn?: { rootId: number; title: string }[] | null
}
/** What a thread's "Continues" card quotes of the archived thread it continues: its title, its outcome if it was done, and its branch. */
export interface ThreadContinues { rootId: number; title: string; outcome: string | null; summary: string | null; branch: string | null; archived: boolean }
/** A channel's threads in the list: the most recently active ones that belong there, and how many it has in all. */
export interface ChannelThreads { channelId: number; total: number; threads: ThreadSummary[]; archived?: number }
export interface FeedState { channelId: number | null; posts: Post[]; thread: ThreadState | null }
