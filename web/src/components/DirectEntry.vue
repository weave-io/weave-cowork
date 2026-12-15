<script setup lang="ts">
import { computed } from 'vue'
import type { Channel } from '../types'
import { store, directPeople, channelLabel } from '../store'
import MemberAvatar from './MemberAvatar.vue'

// A direct or group message in the channel list (everyday conversation, slice 6): the others' avatars and names, with a count when
// something is unread (every message in a direct message is to you).
const props = defineProps<{ channel: Channel; active: boolean }>()
const emit = defineEmits<{ go: [id: number] }>()
const people = computed(() => directPeople(props.channel))
const unread = computed(() => store.unread.channels[String(props.channel.id)] ?? 0)
</script>
<template>
  <button type="button" class="chan" :class="{ active, unread: unread > 0 }" :data-direct="people.map(m => m.handle).join(',')" :aria-current="active ? 'true' : undefined" @click="emit('go', channel.id)">
    <span class="flex w-[14px] shrink-0 justify-center"><MemberAvatar :member="people[0]" size="xs" class="!size-[16px] !text-[7px]" /></span>
    <span class="truncate">{{ channelLabel(channel.id) }}</span>
    <span v-if="people.length > 1" class="shrink-0 text-[11.5px] text-muted">{{ people.length + 1 }}</span>
    <span v-if="unread > 0" class="count" data-testid="direct-unread">{{ unread > 99 ? '99+' : unread }}</span>
  </button>
</template>
