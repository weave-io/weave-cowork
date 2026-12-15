<script setup lang="ts">
import { computed } from 'vue'
import type { Author } from '../types'
import { cn } from '@/lib/utils'
import { Zap } from 'lucide-vue-next'
import { avatarColor, serviceAvatarColor } from '../avatarColors'

// A person is a circle, an agent a rounded square and a service (a CI job: not a member) a hexagon, so you can tell them apart without
// colour. Everyone has their own stable colour (avatarColors.ts); every service has the same quiet slate. The dot on an agent is its
// status, in Fleet's status colours. An automation (not a member either) is a bolt on the accent, a square like an agent's.
const props = defineProps<{ member?: Author | null; size?: 'xs' | 'sm' | 'md' | 'lg'; status?: boolean; class?: string }>()
const service = computed(() => props.member?.kind === 'service')
const automation = computed(() => props.member?.kind === 'automation')
const bg = computed(() => service.value ? serviceAvatarColor : automation.value ? 'var(--accent)' : avatarColor(props.member?.id ?? 0))
// a service named like "checkout-app CI" shows its acronym (CI); everyone else their initials
const initials = computed(() => {
  const words = (props.member?.displayName ?? '?').split(/\s+/)
  const last = words[words.length - 1]
  if (service.value && words.length > 1 && /^[A-Z0-9]{2,3}$/.test(last)) return last
  return words.map(w => w[0]).slice(0, 2).join('').toUpperCase()
})
const px = computed(() => ({ xs: 20, sm: 26, md: 32, lg: 56 }[props.size ?? 'md']))
</script>
<template>
  <span :class="cn('relative grid shrink-0 select-none place-items-center font-semibold text-white', service ? 'hexagon' : member?.kind === 'agent' || automation ? (size === 'xs' ? 'rounded-[6px]' : 'rounded-btn') : 'rounded-full', props.class)"
    :style="{ background: bg, width: px + 'px', height: px + 'px', fontSize: Math.round(px * (service ? 0.34 : 0.4)) + 'px' }" :data-kind="member?.kind">
    <Zap v-if="automation" :size="Math.round(px * 0.5)" aria-hidden="true" />
    <template v-else>{{ initials }}</template>
    <span v-if="status && member?.kind === 'agent'" class="absolute -right-[3px] -bottom-[3px] size-[11px] rounded-full border-2 border-panel-bg"
      :class="member.online ? 'bg-running' : 'bg-muted/60'" />
  </span>
</template>
<style scoped>
.hexagon { clip-path: polygon(25% 4%, 75% 4%, 100% 50%, 75% 96%, 25% 96%, 0 50%); }
</style>
