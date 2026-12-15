<script setup lang="ts">
import SettingsPage from './SettingsPage.vue'
import ModelProviderList from './ModelProviderList.vue'
import { Term } from '@/components/ui/term'

// Settings › Models (was Server settings › Models): the model providers CoWork's gateway sends team agents' model calls to. Their keys stay here,
// never in a sandbox.
</script>
<template>
  <SettingsPage title="Models">
    <template #description>Team agents' model calls go through CoWork's gateway to these <Term term="provider">model providers</Term>. Personal agents use their own <Term term="harness">harness</Term>'s sign-in.</template>
    <section data-testid="settings-models"><ModelProviderList /></section>
  </SettingsPage>
</template>
