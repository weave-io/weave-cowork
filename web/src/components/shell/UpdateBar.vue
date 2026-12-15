<script setup lang="ts">
import { computed } from 'vue'
import { TriangleAlert } from 'lucide-vue-next'
import { useRouter } from 'vue-router'
import { store } from '../../store'
import { troubleLine } from '../../updates'

// Admins only, while updates are failing (ideas/version-and-updates, decision 4): since when, which version still runs, how many tries. People who
// aren't admins see nothing: the server still runs, on the build it had.
const line = computed(() => store.isAdmin && store.updates ? troubleLine(store.updates) : null)
const router = useRouter()
</script>
<template>
  <div v-if="line" class="flex flex-wrap items-center gap-x-2.5 gap-y-1 border-b border-idle/35 bg-idle/12 px-3.5 py-2 text-[13px]" role="status" data-testid="update-bar">
    <TriangleAlert :size="15" class="shrink-0 text-idle-text" aria-hidden="true" />
    <span><b class="font-semibold">{{ line.title }}</b> · {{ line.rest }}</span>
    <button type="button" class="ml-auto cursor-pointer border-0 bg-transparent p-0 font-medium text-accent-text hover:underline" data-testid="update-bar-open" @click="router.push('/settings/updates')">Updates</button>
  </div>
</template>
