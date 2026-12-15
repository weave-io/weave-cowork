<script setup lang="ts">
import { computed, ref } from 'vue'
import { useRouter } from 'vue-router'
import { Pin } from 'lucide-vue-next'
import type { Post } from '../types'
import { get } from '../api'
import { store, memberById, authorById } from '../store'
import { Button } from '@/components/ui/button'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuLabel, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import MemberAvatar from './MemberAvatar.vue'

// The channel's pins (everyday conversation, slice 5), from its header: how many the open feed shows, and the whole list when opened.
const props = defineProps<{ channelId: number }>()
const router = useRouter()
const pins = ref<Post[] | null>(null)
const count = computed(() => store.feed.posts.filter(p => p.pinnedBy != null).length)
async function load(open: boolean) { if (open) { pins.value = null; try { pins.value = await get<Post[]>(`/channels/${props.channelId}/pins`) } catch { pins.value = [] } } }
const go = (p: Post) => router.push({ path: p.threadId ? `/c/${p.channelId}/t/${p.threadId}` : `/c/${p.channelId}`, query: { post: String(p.id) } })
const excerpt = (b: string) => b.length > 120 ? b.slice(0, 120) + '…' : b
</script>
<template>
  <DropdownMenu @update:open="load">
    <DropdownMenuTrigger as-child>
      <Button variant="toolbar-icon" size="sm" class="h-7 gap-1 px-2 text-[13px] font-normal" aria-label="Pinned messages" title="Pinned messages" data-testid="channel-pins">
        <Pin :size="14" /><span v-if="count" data-testid="channel-pins-count">{{ count }}</span>
      </Button>
    </DropdownMenuTrigger>
    <DropdownMenuContent align="end" class="w-[320px]" data-testid="pins-list">
      <DropdownMenuLabel class="text-[12px] font-normal text-muted">Pinned here · anyone in the channel may pin a message</DropdownMenuLabel>
      <div v-if="pins === null" class="px-2 py-1.5 text-[13px] text-muted">Loading…</div>
      <div v-else-if="!pins.length" class="px-2 py-1.5 text-[13px] text-muted" data-testid="pins-empty">Nothing pinned yet. Pin a message from its ⋯ menu.</div>
      <DropdownMenuItem v-for="p in pins ?? []" :key="p.id" class="items-start" data-testid="pin" @select="go(p)">
        <MemberAvatar :member="authorById(p.authorId)" size="xs" class="mt-0.5" />
        <span class="min-w-0"><b class="font-medium">{{ authorById(p.authorId)?.displayName }}</b><span class="block text-[12.5px] whitespace-normal text-muted">{{ excerpt(p.body) }}</span></span>
      </DropdownMenuItem>
    </DropdownMenuContent>
  </DropdownMenu>
</template>
