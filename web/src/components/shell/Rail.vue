<script setup lang="ts">
import { computed } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { Server, Users, Settings } from 'lucide-vue-next'
import weaveLogo from '@/assets/weave_logo.png'
import { Tooltip, TooltipContent, TooltipTrigger } from '@/components/ui/tooltip'
import { store } from '../../store'
import { navOpen } from '../../layout'
import { leaveSettings } from '../settings/leave'
import type { Component } from 'vue'


// Fleet's icon rail: the logo, icon buttons with tooltips, Settings at the bottom. The server's button is the channels (back from Settings,
// to where you were); Settings opens beside the rail in their place (docs/build/settings.md).
const route = useRoute(), router = useRouter()
const inSettings = computed(() => route.path.startsWith('/settings'))
function go(path: string) { navOpen.value = false; router.push(path) }
const items = computed<{ id: string; label: string; icon: Component; active?: boolean; run: () => void }[]>(() => [
  { id: 'server', label: store.serverName, icon: Server, active: !inSettings.value, run: () => { if (inSettings.value) leaveSettings(router); else navOpen.value = !navOpen.value } },
  { id: 'people', label: 'People', icon: Users, run: () => go('/settings/people') },
])
// admins: a pool is offline, or updates are failing; Settings says where
const dot = computed(() => store.isAdmin ? [(store.pools?.offline.length ?? 0) > 0 ? 'A pool is offline' : '', store.updates != null ? 'Updates are failing' : ''].filter(Boolean).join('; ') : '')
</script>
<template>
  <aside class="flex w-12 min-w-12 flex-col items-center py-2" aria-label="Primary navigation">
    <img :src="weaveLogo" alt="Weave" class="mb-1 size-8 object-contain" data-testid="rail-logo">
    <nav class="flex w-full flex-1 flex-col items-center" aria-label="App sections">
      <Tooltip v-for="i in items" :key="i.id">
        <TooltipTrigger as-child>
          <button type="button" :aria-label="i.label" :data-testid="`rail-${i.id}`" class="rail-item" :class="{ active: i.active }" @click="i.run">
            <component :is="i.icon" :size="18" aria-hidden="true" />
          </button>
        </TooltipTrigger>
        <TooltipContent side="right">{{ i.label }}</TooltipContent>
      </Tooltip>
    </nav>
    <Tooltip>
      <TooltipTrigger as-child>
        <button type="button" aria-label="Settings" data-testid="rail-settings" class="rail-item relative" :class="{ active: inSettings }" :aria-current="inSettings ? 'page' : undefined" @click="go('/settings')">
          <Settings :size="18" aria-hidden="true" />
          <span v-if="dot" class="pip" role="img" :aria-label="dot" data-testid="rail-settings-dot" />
        </button>
      </TooltipTrigger>
      <TooltipContent side="right">Settings</TooltipContent>
    </Tooltip>
  </aside>
</template>
<style>
.rail-item { width: 40px; height: 40px; display: flex; align-items: center; justify-content: center; border-radius: var(--radius-btn); color: var(--muted); cursor: pointer; margin-bottom: 2px; border: 1px solid transparent; background: transparent; padding: 0; transition: background var(--transition), color var(--transition); }
.rail-item:hover, .rail-item:focus-visible { background: color-mix(in srgb, var(--text) 5%, transparent); color: var(--text); }
.rail-item.active { color: var(--text); background: color-mix(in srgb, var(--text) 9%, transparent); }
.rail-item .pip { position: absolute; top: 7px; right: 7px; width: 8px; height: 8px; border-radius: 50%; background: var(--idle); box-shadow: 0 0 0 2px var(--main-bg); }
</style>
