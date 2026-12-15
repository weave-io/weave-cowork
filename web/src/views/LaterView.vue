<script setup lang="ts">
import { onMounted, ref, watch } from 'vue'
import { useRouter } from 'vue-router'
import { Bookmark, Menu, Clock } from 'lucide-vue-next'
import { get } from '../api'
import { store, memberById, loadUnread, channelLabel } from '../store'
import { isPhone, navOpen } from '../layout'
import type { Post } from '../types'
import { dueLabel, presets, reminderDone, moveReminder, cancelReminder, toggleSaved, remind } from '../later'
import { toast } from '../toast'
import { Button } from '@/components/ui/button'
import { EmptyState } from '@/components/ui/empty-state'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import MemberAvatar from '../components/MemberAvatar.vue'

// Later (everyday conversation, slice 5): what this person saved, and what they asked to be reminded about. Only they see it.
interface Reminder { id: string; postId: number; channelId: number; channelName: string; threadId: number | null; authorId: number; excerpt: string; dueAt: number; due: boolean; setBy: number; note: string | null }
const router = useRouter()
const tab = ref<'saved' | 'reminders'>('saved')
const saved = ref<{ post: Post; channelName: string }[]>([]), reminders = ref<Reminder[]>([]), loaded = ref(false)
async function load() { const r = await get<{ saved: { post: Post; channelName: string }[]; reminders: Reminder[] }>('/later'); saved.value = r.saved; reminders.value = r.reminders; loaded.value = true }
onMounted(load)
watch(() => [store.viewsVersion, store.unread.reminders, store.unread.later], load)
const go = (x: { channelId: number; threadId: number | null; postId?: number; id?: number }) => router.push({ path: x.threadId ? `/c/${x.channelId}/t/${x.threadId}` : `/c/${x.channelId}`, query: { post: String(x.postId ?? x.id) } })
const excerpt = (b: string) => b.length > 160 ? b.slice(0, 160) + '…' : b
async function act(p: Promise<unknown>, said: string) { try { await p; toast(said); await load(); loadUnread() } catch { toast("That didn't work. Try again.") } }
const setBy = (r: Reminder) => r.setBy === store.meId ? 'set by you' : `set by ${memberById(r.setBy)?.displayName ?? 'an agent'}`
</script>
<template>
  <main class="flex min-h-0 min-w-0 flex-1 flex-col" data-testid="later-view">
    <header class="flex h-12 shrink-0 items-center gap-2.5 border-b border-border px-3 sm:px-4">
      <Button v-if="isPhone" variant="toolbar-icon" size="toolbar-lg" aria-label="Open menu" data-testid="phone-menu" @click="navOpen = true"><Menu :size="18" /></Button>
      <h2 class="m-0 flex items-center gap-1.5 text-[14px] font-medium whitespace-nowrap"><Bookmark :size="16" class="text-muted" aria-hidden="true" />Later</h2>
      <span v-if="!isPhone" class="truncate text-[13px] text-muted">Only you see this list</span>
    </header>
    <div class="thin-scrollbar min-h-0 flex-1 overflow-auto">
      <div class="mx-auto max-w-[820px] px-3 pt-2 pb-6 sm:px-[18px]">
        <div class="mb-2.5 flex gap-0.5 border-b border-border" role="tablist">
          <button v-for="t in (['saved', 'reminders'] as const)" :key="t" type="button" role="tab" :aria-selected="tab === t" :data-tab="t"
            class="-mb-px inline-flex cursor-pointer items-center gap-1.5 border-0 border-b-2 bg-transparent px-2.5 py-2 text-[13px]"
            :class="tab === t ? 'border-accent font-medium text-text' : 'border-transparent text-muted'" @click="tab = t">
            {{ t === 'saved' ? 'Saved' : 'Reminders' }}<span v-if="(t === 'saved' ? saved : reminders).length" class="rounded-full bg-text/8 px-1.5 text-[11px]">{{ (t === 'saved' ? saved : reminders).length }}</span>
          </button>
        </div>

        <template v-if="tab === 'saved'">
          <div v-for="s in saved" :key="s.post.id" class="flex items-start gap-2.5 rounded-btn px-1 py-2 hover:bg-text/4" data-testid="later-saved">
            <MemberAvatar :member="memberById(s.post.authorId)" size="sm" />
            <div class="grid min-w-0 flex-1 gap-0.5">
              <div class="flex items-center gap-1.5 text-[13px]"><b class="shrink-0 font-semibold whitespace-nowrap">{{ memberById(s.post.authorId)?.displayName }}</b><span class="truncate text-muted">in {{ channelLabel(s.post.channelId, s.channelName) }}</span></div>
              <div class="text-[13.5px] break-words text-muted">{{ excerpt(s.post.body) }}</div>
              <div class="mt-1 flex flex-wrap gap-1.5">
                <Button size="sm" variant="outline" @click="go({ channelId: s.post.channelId, threadId: s.post.threadId, id: s.post.id })">Open</Button>
                <DropdownMenu><DropdownMenuTrigger as-child><Button size="sm" variant="ghost">Remind me</Button></DropdownMenuTrigger>
                  <DropdownMenuContent><DropdownMenuItem v-for="t in presets(new Date())" :key="t.label" @select="act(remind(s.post.id, t.at), 'Reminder set.')">{{ t.label }}</DropdownMenuItem></DropdownMenuContent></DropdownMenu>
                <Button size="sm" variant="ghost" data-testid="later-unsave" @click="act(toggleSaved(s.post.id), 'Taken out of Later.')">Remove</Button>
              </div>
            </div>
          </div>
          <EmptyState v-if="loaded && !saved.length" :icon="Bookmark" title="Nothing saved" description="Save a message from its ⋯ menu, and it waits here." />
        </template>

        <template v-else>
          <div v-for="r in reminders" :key="r.id" class="flex items-start gap-2.5 rounded-btn px-1 py-2 hover:bg-text/4" data-testid="later-reminder" :data-due="r.due || undefined">
            <MemberAvatar :member="memberById(r.authorId)" size="sm" />
            <div class="grid min-w-0 flex-1 gap-0.5">
              <div class="flex flex-wrap items-center gap-1.5 text-[13px]">
                <span class="rounded-[4px] px-1.5 text-[11px] leading-[18px] font-semibold" :class="r.due ? 'text-idle-text' : 'text-complete-text'" :style="{ background: `color-mix(in srgb, var(${r.due ? '--idle' : '--complete'}) 14%, transparent)` }">{{ r.due ? 'Due' : dueLabel(r.dueAt, new Date()) }}</span>
                <b class="shrink-0 font-semibold whitespace-nowrap">{{ memberById(r.authorId)?.displayName }}</b><span class="truncate text-muted">in {{ channelLabel(r.channelId, r.channelName) }} · {{ setBy(r) }}</span>
              </div>
              <div v-if="r.note" class="text-[13.5px]">{{ r.note }}</div>
              <div class="text-[13.5px] break-words text-muted">{{ r.excerpt }}</div>
              <div class="mt-1 flex flex-wrap gap-1.5">
                <Button size="sm" variant="outline" data-testid="reminder-done" @click="act(reminderDone(r.id), 'Done.')">Done</Button>
                <DropdownMenu><DropdownMenuTrigger as-child><Button size="sm" variant="ghost" data-testid="reminder-move"><Clock :size="13" />{{ r.due ? 'Snooze' : 'Change time' }}</Button></DropdownMenuTrigger>
                  <DropdownMenuContent><DropdownMenuItem v-for="t in presets(new Date())" :key="t.label" @select="act(moveReminder(r.id, t.at), `Moved to ${dueLabel(t.at, new Date())}.`)">{{ t.label }}</DropdownMenuItem></DropdownMenuContent></DropdownMenu>
                <Button size="sm" variant="ghost" @click="go({ channelId: r.channelId, threadId: r.threadId, postId: r.postId })">Open</Button>
                <Button size="sm" variant="ghost" @click="act(cancelReminder(r.id), 'Reminder cancelled.')">Cancel it</Button>
              </div>
            </div>
          </div>
          <EmptyState v-if="loaded && !reminders.length" :icon="Clock" title="No reminders" description="Ask to be reminded about a message from its ⋯ menu." />
        </template>
      </div>
    </div>
  </main>
</template>
