import { reactive } from 'vue'
import { get, put, del, post } from './api'

/** The times "Remind me about this" offers, from now: in an hour, tomorrow at 9:00, and next Monday at 9:00 (local time). */
export function presets(now: Date): { label: string; at: number }[] {
  const at9 = (d: Date) => { const x = new Date(d); x.setHours(9, 0, 0, 0); return x }
  const tomorrow = at9(new Date(now.getFullYear(), now.getMonth(), now.getDate() + 1))
  const toMonday = ((8 - now.getDay()) % 7) || 7
  const monday = at9(new Date(now.getFullYear(), now.getMonth(), now.getDate() + toMonday))
  return [{ label: 'In an hour', at: now.getTime() + 3600_000 }, { label: 'Tomorrow', at: tomorrow.getTime() }, { label: 'Monday', at: monday.getTime() }]
}

/** When a reminder is due, as a person reads it: "11:00 AM" today, "Tomorrow, 9:00 AM", or "Mon 22 Dec, 9:00 AM". */
export function dueLabel(at: number, now: Date): string {
  const d = new Date(at)
  const time = d.toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' })
  const day = (x: Date) => new Date(x.getFullYear(), x.getMonth(), x.getDate()).getTime()
  const days = Math.round((day(d) - day(now)) / 86400_000)
  if (days === 0) return time
  if (days === 1) return `Tomorrow, ${time}`
  return `${d.toLocaleDateString([], { weekday: 'short', day: 'numeric', month: 'short' })}, ${time}`
}

/** The posts this person saved (Later), so a post can show its bookmark as on. */
export interface ScheduledMessage { id: string; channelId: number; channelName: string | null; threadId: number | null; body: string; sendAt: number; state: 'waiting' | 'not-sent'; why: string | null }
export interface LaterReminder { id: string; postId: number; threadRoot: number; dueAt: number; due: boolean; setBy: number; note: string | null }
export const later = reactive({ saved: new Set<number>(), scheduled: [] as ScheduledMessage[], reminders: [] as LaterReminder[] })
export async function loadSaved() {
  try { const r = await get<{ saved: { post: { id: number } }[]; reminders: LaterReminder[] }>('/later'); later.saved = new Set(r.saved.map(s => s.post.id)); later.reminders = r.reminders } catch { /* signed out */ }
}
export async function toggleSaved(postId: number) {
  const on = later.saved.has(postId)
  const next = new Set(later.saved); if (on) next.delete(postId); else next.add(postId); later.saved = next
  try { await (on ? del : put)(`/posts/${postId}/saved`) } catch { await loadSaved() }
}
export const remind = (postId: number, dueAt: number) => post(`/posts/${postId}/reminders`, { dueAt })
export const reminderDone = (id: string) => post(`/reminders/${id}/done`, {})
export const moveReminder = (id: string, dueAt: number) => put(`/reminders/${id}`, { dueAt })
export const cancelReminder = (id: string) => del(`/reminders/${id}`)

/** This person's scheduled messages (slice 8): waiting, or that couldn't be sent. */
export async function loadScheduled() {
  try { later.scheduled = await get<ScheduledMessage[]>('/scheduled') } catch { /* signed out */ }
}
export async function schedule(channelId: number, threadId: number | null, body: string, sendAt: number) {
  await post(`/channels/${channelId}/scheduled`, { body, sendAt, threadId }); await loadScheduled()
}
export const sendScheduledNow = async (id: string) => { await post(`/scheduled/${id}/send`, {}); await loadScheduled() }
export const moveScheduled = async (id: string, sendAt: number) => { await put(`/scheduled/${id}`, { sendAt }); await loadScheduled() }
export const dropScheduled = async (id: string) => { await del(`/scheduled/${id}`); await loadScheduled() }
/** The times "Send later" offers: tomorrow and Monday at 9:00, and Friday at 4 PM when that's still ahead (local time). */
export function sendLaterPresets(now: Date): { label: string; at: number }[] {
  const [, tomorrow, monday] = presets(now)
  const toFriday = ((5 - now.getDay()) + 7) % 7
  const friday = new Date(now.getFullYear(), now.getMonth(), now.getDate() + toFriday, 16, 0, 0, 0)
  const list = [tomorrow, monday]
  if (friday.getTime() > now.getTime()) list.push({ label: 'Friday', at: friday.getTime() })
  return list
}
