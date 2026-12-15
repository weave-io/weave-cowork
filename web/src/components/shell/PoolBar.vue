<script setup lang="ts">
import { computed } from 'vue'
import { CloudOff } from 'lucide-vue-next'
import { useRouter } from 'vue-router'
import { store } from '../../store'
import { formatTime } from '@/lib/format'

// Admins only, while no pool is online (brief 1.1, decision 3): since when, and how many threads wait. People who aren't admins never see it;
// they see it in their own threads.
const n = computed(() => store.pools?.noneOnline ? store.pools : null)
const waiting = computed(() => {
  const p = n.value; if (!p || p.waitingThreads === 0) return ''
  return ` · ${p.waitingThreads} thread${p.waitingThreads === 1 ? ' is' : 's are'} waiting${p.waitingFor ? ` for ${p.waitingFor}` : ''}`
})
const router = useRouter()
</script>
<template>
  <div v-if="store.isAdmin && n" class="flex flex-wrap items-center gap-x-2.5 gap-y-1 border-b border-idle/35 bg-idle/12 px-3.5 py-2 text-[13px]" role="status" data-testid="pool-bar">
    <CloudOff :size="15" class="shrink-0 text-idle-text" aria-hidden="true" />
    <span><b class="font-semibold">No pool online</b><template v-if="n.since"> since {{ formatTime(n.since) }}</template>{{ waiting }}</span>
    <button type="button" class="ml-auto cursor-pointer border-0 bg-transparent p-0 font-medium text-accent-text hover:underline" data-testid="pool-bar-open" @click="router.push('/settings/where-agents-run')">Where agents run</button>
  </div>
</template>
