<script setup lang="ts">
import { computed } from 'vue'
import type { Artifact, ArtifactVersion } from '@/artifacts'
import { parseCsv } from '@/artifacts'
// A CSV file as a table: the first row is the header, at most 2,000 rows.
const props = defineProps<{ artifact: Artifact; version: ArtifactVersion; text: string | null }>()
const csv = computed(() => parseCsv(props.text ?? ''))
</script>
<template>
  <div class="rounded-[8px] bg-card-bg p-3 shadow-[0_1px_3px_rgba(0,0,0,.2)]">
    <div class="doc"><div class="table-wrap"><table data-testid="artifact-table">
      <thead><tr><th v-for="(h, i) in csv.rows[0] ?? []" :key="i">{{ h }}</th></tr></thead>
      <tbody><tr v-for="(r, i) in csv.rows.slice(1)" :key="i"><td v-for="(c, j) in r" :key="j">{{ c }}</td></tr></tbody>
    </table></div></div>
    <p class="mt-2 text-[12px] text-muted">{{ Math.max(0, csv.rows.length - 1) }} rows<template v-if="csv.more">, the first 2,000 shown. Download it for the rest.</template></p>
  </div>
</template>
