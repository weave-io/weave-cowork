<script setup lang="ts">
import SettingsPage from './SettingsPage.vue'
import ModelProviderList from './ModelProviderList.vue'

// Settings › Models (was Server settings › Models): the model providers CoWork's gateway sends team agents' model calls to. Their keys stay here,
// never in a sandbox.
</script>
<template>
  <SettingsPage title="Models" description="Team agents' model calls go through CoWork's gateway to these model providers. Personal agents use their own harness's sign-in.">
    <section data-testid="settings-models"><ModelProviderList /></section>
  </SettingsPage>
</template>
