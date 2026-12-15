import type { Member } from './types'

/** A person's status as one line: "🌴 On leave until Mon 22 Dec". Empty when they have none. */
export function statusLine(m: Pick<Member, 'personStatus'> | null | undefined): string {
  const s = m?.personStatus
  return s ? `${s.emoji ? s.emoji + ' ' : ''}${s.text}` : ''
}

/** The statuses a person picks from, and when each clears: today (midnight), in two hours, or a date. */
export function statusPresets(now: Date): { emoji: string; text: string; until: number | null }[] {
  const midnight = new Date(now.getFullYear(), now.getMonth(), now.getDate() + 1).getTime()
  return [
    { emoji: '🗓️', text: 'In meetings', until: midnight },
    { emoji: '🎧', text: 'Focusing', until: now.getTime() + 2 * 3600_000 },
    { emoji: '🤒', text: 'Off sick', until: midnight },
    { emoji: '🌴', text: 'On leave', until: null },
  ]
}
