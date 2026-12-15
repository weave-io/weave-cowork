<script setup lang="ts">
import { Check, Monitor } from 'lucide-vue-next'
import { signOut, me } from '../../store'
import { selection, setTheme, themes } from '../../theme'
import SettingsPage from './SettingsPage.vue'
import MemberAvatar from '../MemberAvatar.vue'
import { Button } from '@/components/ui/button'

// Profile and appearance (was the rail's Settings dialog): who you are here, and the theme this browser remembers.
</script>
<template>
  <SettingsPage title="Profile and appearance" description="How you show up, and how CoWork looks in this browser.">
    <div class="flex items-center gap-3 rounded-card border border-border bg-card-bg px-4 py-3" data-testid="profile-who">
      <MemberAvatar :member="me" size="md" />
      <div class="min-w-0 flex-1">
        <div class="truncate text-[13.5px] font-medium">{{ me?.displayName }}</div>
        <div class="truncate text-[12.5px] text-muted">@{{ me?.handle }} · signed in with single sign-on</div>
      </div>
      <Button variant="outline" size="sm" data-testid="profile-sign-out" @click="signOut()">Sign out</Button>
    </div>
    <h3 class="mt-6 mb-2 text-[14px] font-semibold">Theme</h3>
    <p class="mt-0 mb-2 text-[12.5px] text-muted">Remembered in this browser.</p>
    <div class="grid grid-cols-1 gap-2 sm:grid-cols-2" role="radiogroup" aria-label="Theme">
      <button type="button" role="radio" :aria-checked="selection === 'system'" class="theme-card" :class="{ on: selection === 'system' }" data-theme-card="system" @click="setTheme('system')">
        <Monitor :size="16" class="text-muted" aria-hidden="true" /><span class="flex-1 text-left text-[13px]">System</span><Check v-if="selection === 'system'" :size="14" class="text-accent-text" />
      </button>
      <button v-for="t in themes" :key="t.id" type="button" role="radio" :aria-checked="selection === t.id" class="theme-card" :class="{ on: selection === t.id }" :data-theme-card="t.id" @click="setTheme(t.id)">
        <span class="flex shrink-0 overflow-hidden rounded-full border border-border"><i v-for="c in t.swatches" :key="c" class="block size-3.5" :style="{ background: c }" /></span>
        <span class="flex-1 text-left text-[13px]">{{ t.label }}</span><Check v-if="selection === t.id" :size="14" class="text-accent-text" />
      </button>
    </div>
  </SettingsPage>
</template>
<style scoped>
.theme-card { display: flex; align-items: center; gap: 10px; padding: 8px 10px; border: 1px solid var(--border); border-radius: var(--radius-btn); background: var(--card-bg); color: var(--text); cursor: pointer; transition: border-color var(--transition), background var(--transition); }
.theme-card:hover { background: color-mix(in srgb, var(--text) 5%, var(--card-bg)); }
.theme-card.on { border-color: var(--accent); background: var(--accent-dim); }
</style>
