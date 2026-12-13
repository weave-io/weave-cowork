<script setup lang="ts">
import { computed } from 'vue'
import type { Artifact, ArtifactVersion } from '@/artifacts'
import { renderDocument } from '@/render'
import { handles } from '@/store'
// A markdown document, rendered here with the posts' sanitiser; its images come from its own address.
const props = defineProps<{ artifact: Artifact; version: ArtifactVersion; text: string | null }>()
const doc = computed(() => props.text != null ? renderDocument(props.text, props.version.base, handles.value) : '')
</script>
<template>
  <article class="doc mx-auto max-w-[760px] rounded-[8px] bg-card-bg px-7 py-6 shadow-[0_1px_3px_rgba(0,0,0,.2)]" data-testid="artifact-doc" v-html="doc" />
</template>
