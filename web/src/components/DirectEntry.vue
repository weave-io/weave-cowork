<script setup lang="ts">
import { computed } from 'vue'
import type { Channel } from '../types'
import { store, directPeople, channelLabel } from '../store'
import MemberAvatar from './MemberAvatar.vue'
import { Lock } from 'lucide-vue-next'
import { side } from '../sideState'

// A direct or group message in the channel list (everyday conversation, slice 6): the others' avatars and names, with a count when
// something is unread (every message in a direct message is to you).
const props = defineProps<{ channel: Channel; active: boolean }>()
const emit = defineEmits<{ go: [id: number] }>()
const people = computed(() => directPeople(props.channel))
const unread = computed(() => store.unread.channels[String(props.channel.id)] ?? 0)
// a side conversation in it (slice 3): what the latest is about, on a second line
const about = computed(() => side.latest[props.channel.id] ?? null)
</script>
<template>
  <button type="button" class="chan" :class="{ active, unread: unread > 0 }" :data-direct="people.map(m => m.handle).join(',')" :aria-current="active ? 'true' : undefined" @click="emit('go', channel.id)">
    <span class="flex w-[14px] shrink-0 justify-center"><MemberAvatar :member="people[0]" size="xs" class="!size-[16px] !text-[7px]" /></span>
    <span v-if="about" class="grid min-w-0 py-1 leading-[17px]"><span class="truncate">{{ channelLabel(channel.id) }}</span>
      <span class="flex min-w-0 items-center gap-1 text-[11.5px] font-normal text-muted" data-testid="direct-about"><Lock :size="10" class="shrink-0" aria-hidden="true" /><span class="truncate">about {{ about.aboutTitle }}</span></span></span>
    <span v-else class="truncate">{{ channelLabel(channel.id) }}</span>
    <span v-if="people.length > 1" class="shrink-0 text-[11.5px] text-muted">{{ people.length + 1 }}</span>
    <span v-if="unread > 0" class="count" data-testid="direct-unread">{{ unread > 99 ? '99+' : unread }}</span>
  </button>
</template>
