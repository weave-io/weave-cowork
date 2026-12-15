// A mention that didn't reach its agent (decided 12 December 2026, ideas/mentions-that-cant-reach): whoever asked sees a private line under
// their post; whoever can fix it gets a request in their inbox, with one button that runs the same command as the settings screen it stands in for.

/** Why the agent didn't take it: its grant (owner only, members only), or it isn't in the project or the channel, or it has no runner. */
export type RefusalReason = 'owner' | 'members' | 'project' | 'channel' | 'direct' | 'runner'

/** What only whoever asked sees under their post. */
export interface PrivateLine {
  id: number; postId: number; agentId: number; reason: RefusalReason
  /** why, in one sentence */
  says: string
  /** who has been asked to fix it, by name */
  asked: string
  /** what changed, once someone fixed it */
  fixed: string | null
}

/** Something only this person can do so the agent can take the work. */
export interface FixRequest {
  id: number; reason: Exclude<RefusalReason, 'runner'>; agentId: number; askerId: number
  /** null when the person can't see the channel it was asked in */
  postId: number | null; threadId: number | null; channelId: number | null; channelName: string | null
  projectId: number | null; projectName: string | null; excerpt: string | null; at: number
}

/** The request's first line: who asked which agent. */
export function headline(r: FixRequest, asker: string, agent: string) {
  return r.reason === 'owner' || r.reason === 'members' || r.reason === 'direct' ? `${asker} asked ${agent} for something, and it didn't take it.` : `${asker} mentioned ${agent}, but it didn't see it.`
}

/** Why, as the person who can fix it reads it. */
export function why(r: FixRequest, asker: string, agent: string) {
  switch (r.reason) {
    case 'owner': return `In ${r.projectName}, ${agent} only takes work from you.`
    case 'members': return `${agent} only takes work from ${r.projectName}'s members, and ${asker} isn't one.`
    case 'project': return `${agent} isn't in ${r.projectName}.`
    case 'channel': return `${agent} isn't in #${r.channelName}.`
    case 'direct': return `In this conversation, ${agent} only takes work from you.`
  }
}

/** The button, and the command it runs: the one its settings screen runs. */
export function fix(r: FixRequest, asker: string, agent: string): { label: string; method: 'PUT'; path: string; body: unknown; done: string } {
  switch (r.reason) {
    case 'owner': return { label: `Let anyone in ${r.projectName} give it work`, method: 'PUT', path: `/projects/${r.projectId}/agents/${r.agentId}`, body: { takesWorkFrom: 'members' }, done: `${agent} takes work from anyone in ${r.projectName}. ${asker} has been told.` }
    case 'members': return { label: `Add ${asker} to ${r.projectName}`, method: 'PUT', path: `/projects/${r.projectId}/members/${r.askerId}`, body: { role: 'member' }, done: `${asker} is in ${r.projectName} now, and has been told.` }
    case 'project': return { label: `Add ${agent} to ${r.projectName}`, method: 'PUT', path: `/projects/${r.projectId}/agents/${r.agentId}`, body: { takesWorkFrom: 'members' }, done: `${agent} is in ${r.projectName} now. ${asker} has been told.` }
    case 'channel': return { label: `Add ${agent} to #${r.channelName}`, method: 'PUT', path: `/channels/${r.channelId}/members/${r.agentId}`, body: {}, done: `${agent} is in #${r.channelName} now. ${asker} has been told.` }
    case 'direct': return { label: `Let ${asker} give ${agent} work here`, method: 'PUT', path: `/direct/${r.channelId}/agents/${r.agentId}/people/${r.askerId}`, body: {}, done: `${agent} takes work from ${asker} in this conversation now. ${asker} has been told.` }
  }
}
