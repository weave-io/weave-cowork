<script setup lang="ts">
import { computed } from 'vue'
import type { Artifact, ArtifactVersion } from '@/artifacts'
import { jsonTable } from '@/artifacts'
// JSON: a table when it's a list of objects, else the JSON itself, indented.
const props = defineProps<{ artifact: Artifact; version: ArtifactVersion; text: string | null }>()
const json = computed(() => {
  const text = props.text ?? ''
  try { const v = JSON.parse(text); return { table: jsonTable(v), pretty: JSON.stringify(v, null, 2) } } catch { return { table: null, pretty: text } }
})
const cell = (v: unknown) => v == null ? '' : typeof v === 'object' ? JSON.stringify(v) : String(v)
</script>
<template>
  <div class="rounded-[8px] bg-card-bg p-3 shadow-[0_1px_3px_rgba(0,0,0,.2)]">
    <div v-if="json.table" class="doc"><div class="table-wrap"><table data-testid="artifact-table">
      <thead><tr><th v-for="c in json.table.columns" :key="c">{{ c }}</th></tr></thead>
      <tbody><tr v-for="(r, i) in json.table.rows" :key="i"><td v-for="(c, j) in r" :key="j">{{ cell(c) }}</td></tr></tbody>
    </table></div></div>
    <pre v-else class="m-0 border-0" data-testid="artifact-json">{{ json.pretty }}</pre>
  </div>
</template>
