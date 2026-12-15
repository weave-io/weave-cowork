import type { Member, Reaction } from './types'

/** The emoji the picker offers first. Signals (✅ and 🛑 from whoever answers for an agent) come with slice 2. */
export const FREQUENT = ['👍', '✅', '👀', '🙏', '🎉', '😂', '❤️', '🚀', '🤔', '🔥', '👏', '💯', '😬', '🙌', '☕', '👎']

/** Who reacted, as the chip's tooltip says it: "You, Sam Okafor and reviewer". */
export function whoReacted(r: Reaction, meId: number, memberById: (id: number) => Member | undefined): string {
  const names = r.memberIds.map(id => id === meId ? 'You' : memberById(id)?.displayName ?? 'someone')
  return names.length <= 1 ? names.join('') : `${names.slice(0, -1).join(', ')} and ${names[names.length - 1]}`
}

/** The post's reactions with this person's reaction added or taken away, as the server will record it: the same emoji once, in the order it was first added. */
export function toggled(reactions: Reaction[], emoji: string, meId: number): Reaction[] {
  const found = reactions.find(r => r.emoji === emoji)
  if (!found) return [...reactions, { emoji, memberIds: [meId] }]
  const memberIds = found.memberIds.includes(meId) ? found.memberIds.filter(id => id !== meId) : [...found.memberIds, meId]
  return reactions.map(r => r === found ? { emoji, memberIds } : r).filter(r => r.memberIds.length > 0)
}

/** A chip that only agents added shows the agent's avatar instead of a count (its 👀 says it took the work). */
export function onlyAgent(r: Reaction, memberById: (id: number) => Member | undefined): Member | null {
  if (r.memberIds.length !== 1) return null
  const m = memberById(r.memberIds[0])
  return m?.kind === 'agent' ? m : null
}
