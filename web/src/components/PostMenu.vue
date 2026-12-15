<script setup lang="ts">
import { computed } from 'vue'
import { MoreHorizontal, Bookmark, Clock, Pin, Check } from 'lucide-vue-next'
import type { Post } from '../types'
import { store, loadUnread } from '../store'
import { put, del } from '../api'
import { later, toggleSaved, remind, presets } from '../later'
import { Button } from '@/components/ui/button'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuSeparator, DropdownMenuSub, DropdownMenuSubContent, DropdownMenuSubTrigger, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'

// A post's other tools (everyday conversation, slice 5): save it for later, be reminded about it, pin it to its channel.
const props = defineProps<{ post: Post }>()
const emit = defineEmits<{ said: [text: string] }>()
const channel = computed(() => store.channels.find(c => c.id === props.post.channelId)?.name ?? '')
const saved = computed(() => later.saved.has(props.post.id))
const times = computed(() => presets(new Date()))
const when = (at: number) => new Date(at).toLocaleString([], { weekday: 'short', hour: 'numeric', minute: '2-digit' })
async function remindAt(at: number, label: string) {
  try { await remind(props.post.id, at); emit('said', `I'll remind you ${label === 'In an hour' ? 'in an hour' : label === 'Tomorrow' ? 'tomorrow at 9:00' : 'on Monday at 9:00'}. It's in Later.`); loadUnread() }
  catch (e: any) { emit('said', e?.message ?? "Couldn't set the reminder. Try again.") }
}
async function save() { await toggleSaved(props.post.id); emit('said', saved.value ? 'Saved to Later.' : 'Taken out of Later.'); loadUnread() }
async function pin() {
  const on = props.post.pinnedBy != null
  try { await (on ? del : put)(`/posts/${props.post.id}/pin`); emit('said', on ? `Unpinned from #${channel.value}.` : `Pinned to #${channel.value}.`) } catch { /* nothing changed */ }
}
</script>
<template>
  <DropdownMenu>
    <DropdownMenuTrigger as-child>
      <Button variant="outline" size="sm" class="h-7 w-7 px-0" aria-label="More" title="More" data-testid="post-more"><MoreHorizontal :size="13" aria-hidden="true" /></Button>
    </DropdownMenuTrigger>
    <DropdownMenuContent align="end" class="w-[230px]" data-testid="post-menu">
      <DropdownMenuItem data-testid="post-save" @select="save"><Bookmark />{{ saved ? 'Remove from Later' : 'Save for later' }}<Check v-if="saved" class="ml-auto" /></DropdownMenuItem>
      <DropdownMenuSub>
        <DropdownMenuSubTrigger data-testid="post-remind"><Clock />Remind me about this</DropdownMenuSubTrigger>
        <DropdownMenuSubContent class="w-[200px]">
          <DropdownMenuItem v-for="t in times" :key="t.label" :data-remind="t.label" @select="remindAt(t.at, t.label)">{{ t.label }}<span class="ml-auto text-[12px] text-muted">{{ when(t.at) }}</span></DropdownMenuItem>
        </DropdownMenuSubContent>
      </DropdownMenuSub>
      <DropdownMenuSeparator />
      <DropdownMenuItem data-testid="post-pin" @select="pin"><Pin />{{ post.pinnedBy != null ? 'Unpin' : `Pin to #${channel}` }}</DropdownMenuItem>
    </DropdownMenuContent>
  </DropdownMenu>
</template>
