<script setup lang="ts">
import { computed } from 'vue'
import { store } from '../../store'
import { versionLabel } from '../../version'
import SettingsPage from './SettingsPage.vue'

// Settings › General: this server, as it is (its name, its address, how people sign in, its version). Nothing here changes yet.
const address = location.origin
const version = computed(() => versionLabel(store.serverVersion) ?? 'a build without a version')
</script>
<template>
  <SettingsPage title="General" description="This server.">
    <dl class="kv rounded-card border border-border bg-card-bg px-4 py-3" data-testid="general">
      <dt>Name</dt><dd data-testid="general-name">{{ store.serverName }}</dd>
      <dt>Address</dt><dd class="font-mono text-[12.5px]">{{ address }}</dd>
      <dt>Sign-in</dt><dd>Single sign-on (OpenID Connect)</dd>
      <dt>Version</dt><dd>CoWork {{ version }}</dd>
    </dl>
  </SettingsPage>
</template>
<style scoped>
.kv { display: grid; grid-template-columns: 150px minmax(0, 1fr); gap: 8px 16px; margin: 0; font-size: 13px; }
.kv dt { color: var(--muted); }
.kv dd { margin: 0; overflow-wrap: anywhere; }
@media (max-width: 767px) { .kv { grid-template-columns: minmax(0, 1fr); gap: 2px; } .kv dd { margin-bottom: 8px; } }
</style>
