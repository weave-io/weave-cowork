// The settled words, explained where they first appear (docs/build/settings.md, decision 5; the prototype's TERMS): a sentence each, and a link
// to the page where the thing is, when you may open it. Shown by the shared Term part (components/ui/term).

export type TermId = 'pool' | 'sandbox' | 'runner' | 'harness' | 'provider' | 'team' | 'personal' | 'standing' | 'answers' | 'machine'
type Place = 'where' | 'machines' | 'models' | 'agents'
interface Explained { title: string; text: string; place: Place | null }

export const TERMS: Record<TermId, Explained> = {
  pool: { title: 'Pool', text: 'A machine (or a cloud service) that starts a sandbox for each thread of a team agent. Team agents share the server’s pools: CoWork picks one with a free slot.', place: 'where' },
  sandbox: { title: 'Sandbox', text: 'A fresh container for one thread: the harness, the thread’s workspace, and nothing else. It never holds a key or a token for an outside service.', place: 'where' },
  runner: { title: 'Runner', text: 'The CoWork process that runs harness sessions: on a person’s machine for a personal agent, inside a sandbox for a team agent.', place: 'machines' },
  harness: { title: 'Harness', text: 'The agent program itself: OpenCode, Claude Code, Copilot. CoWork talks to any harness that speaks ACP.', place: null },
  provider: { title: 'Model provider', text: 'Where a team agent’s model calls go: an Anthropic or OpenAI key, or a service that speaks their API. The key stays on the server; CoWork’s gateway adds it on the way out.', place: 'models' },
  team: { title: 'Team agent', text: 'Made by an admin, enabled per project. Each thread gets its own sandbox on a pool, and it uses the server’s models. Whoever starts a thread answers its asks.', place: 'agents' },
  personal: { title: 'Personal agent', text: 'Belongs to one person and runs on their machine, with their harness and their model. It answers only to them.', place: 'agents' },
  standing: { title: 'Standing access', text: 'What a project’s lead lets its agents use without asking: repositories, tools. For anything else an agent asks, and whoever answers for it decides, for that task only.', place: null },
  answers: { title: 'Who answers', text: 'The person an agent’s asks go to. A personal agent’s owner; for a team agent, whoever started the thread, then the project’s leads after 30 minutes.', place: null },
  machine: { title: 'Machine', text: 'A computer where a person runs cowork-runner for their personal agents. It connects out to CoWork, so nothing needs to reach it.', place: 'machines' },
}

/** Where a word's link goes, if you may open it: pools and models are admins' pages; anyone else's machines are under Your machines. */
export function termLink(id: TermId, isAdmin: boolean): { path: string; label: string } | null {
  const place = TERMS[id].place
  if (place === 'agents') return { path: '/settings/agents', label: 'Agents' }
  if (place === 'machines') return { path: '/settings/where-agents-run', label: isAdmin ? 'Where agents run' : 'Your machines' }
  if (!isAdmin) return null
  if (place === 'where') return { path: '/settings/where-agents-run', label: 'Where agents run' }
  if (place === 'models') return { path: '/settings/models', label: 'Models' }
  return null
}
