// Turn into a Diagram or a Plan (whiteboard slice 4, decision 6; mockups/cowork/whiteboard.html, step 8): on a selection, it gives the work to an
// agent in the thread as the person's own mention, quoting the parts, and the canvas the agent makes links back to them. What the browser needs,
// pure of the page: which agent makes it, what the mention says, and the words for where a canvas came from and what parts turned into.
import { selectionWords, type PartInfo } from './agents'

export type TurnIntoKind = 'diagram' | 'plan'
export const TURN_INTO: { kind: TurnIntoKind; label: string; what: string }[] = [
  { kind: 'diagram', label: 'A Diagram', what: 'A flowchart, as Mermaid text' },
  { kind: 'plan', label: 'A Plan', what: 'A checklist of steps, each with who does it' },
]
const A: Record<TurnIntoKind, string> = { diagram: 'a Diagram', plan: 'a Plan' }

export interface AgentInThread { id: number; handle: string }

/** The agent that makes it, by default: of the thread's agents, the one that last posted in it, else the first to join it; none when no agent is
 *  in the thread. */
export function turnIntoAgent<T extends AgentInThread>(agents: T[], replies: { authorId: number }[]): T | null {
  for (let i = replies.length - 1; i >= 0; i--) {
    const a = agents.find(x => x.id === replies[i].authorId)
    if (a) return a
  }
  return agents[0] ?? null
}

/** The mention Turn into posts as the person: "@researcher turn Happy path into a Diagram". */
export const turnIntoBody = (handle: string, what: string, kind: TurnIntoKind) => `@${handle} turn ${what} into ${A[kind]}`

/** What a canvas was made from, in words: its section's name, else the parts ("Happy path", "4 stickies"). */
export function madeFromWords(from: { parts: string[]; section: string | null }, parts: Record<string, PartInfo> | null | undefined): string {
  if (from.section) return parts?.[from.section]?.label ?? 'a section'
  return selectionWords(from.parts, parts)
}

/** The part a link back goes to: the section, else the first part. */
export const madeFromPart = (from: { parts: string[]; section: string | null }) => from.section ?? from.parts[0] ?? null

export interface TurnedInto { canvasId: number; kind: string; title: string; by: number; behalf: number | null; parts: string[]; section: string | null }

/** What a board's parts turned into, by where it shows on the board: under a section, or by the part a selection of loose parts starts with. */
export function turnedIntoByPart(list: TurnedInto[] | null | undefined): Map<string, TurnedInto[]> {
  const by = new Map<string, TurnedInto[]>()
  for (const t of list ?? []) {
    const at = madeFromPart(t)
    if (at) by.set(at, [...(by.get(at) ?? []), t])
  }
  return by
}
