<script setup lang="ts">
import { computed } from 'vue'
import { Hash, Lock, Volume2 } from 'lucide-vue-next'
import { store, directPeople, channelLabel, me } from '../store'
import MemberAvatar from './MemberAvatar.vue'

// A conversation's name where a post or thread says where it is, with its mark: #checkout-app (a lock if it's private, a speaker for voice),
// or for a direct or group message the avatar and names of who it's with ("researcher", "Rosa and researcher"), as the sidebar shows it,
// never the name it's stored under (dm-…). `name` is what to show for a channel this browser doesn't have (the server's name for it).
const props = withDefaults(defineProps<{ channelId: number | null | undefined; name?: string | null; size?: number }>(), { name: null, size: 13 })
const channel = computed(() => store.channels.find(c => c.id === props.channelId) ?? null)
const direct = computed(() => channel.value?.kind === 'direct')
const avatar = computed(() => channel.value && direct.value ? directPeople(channel.value)[0] ?? me.value : null)
const label = computed(() => direct.value ? channelLabel(props.channelId) : channel.value?.name ?? props.name ?? '')
</script>
<template>
  <span class="inline-flex min-w-0 items-center gap-0.5" :data-kind="channel?.kind">
    <span v-if="direct" class="flex shrink-0" aria-hidden="true">
      <MemberAvatar :member="avatar" size="xs" :style="{ width: `${size + 2}px`, height: `${size + 2}px`, fontSize: `${Math.round((size + 2) * 0.4)}px` }" />
    </span>
    <Volume2 v-else-if="channel?.kind === 'voice'" :size="size" class="shrink-0" aria-hidden="true" />
    <Lock v-else-if="channel?.isPrivate" :size="size" class="shrink-0" aria-hidden="true" />
    <Hash v-else :size="size" class="shrink-0" aria-hidden="true" />
    <span class="truncate" data-channel-name>{{ label }}</span>
  </span>
</template>
