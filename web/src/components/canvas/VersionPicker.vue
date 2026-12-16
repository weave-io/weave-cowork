<script setup lang="ts">
import { computed } from 'vue'
import { Bookmark, Check, ChevronDown, History } from 'lucide-vue-next'
import { memberById } from '@/store'
import type { VersionEntry } from '@/canvas/history'
import MemberAvatar from '../MemberAvatar.vue'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuLabel, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'

// The canvas's version picker (Canvas history, mockups/cowork/canvas-versions.html): "Now", then its named versions and the versions its
// changes were grouped into, under the day they're from, each with who changed it. Opening it asks for the canvas again (`open`), so versions
// made since it loaded are there.
const props = defineProps<{ versions: VersionEntry[]; modelValue: number }>()
const emit = defineEmits<{ 'update:modelValue': [version: number]; open: [] }>()

const picked = computed(() => props.versions.find(v => v.version === props.modelValue) ?? props.versions[0])
// the entries with the day each starts under ("Now" under none)
const rows = computed(() => props.versions.map((v, i) => ({ v, day: v.mark !== 'now' && v.day && v.day !== props.versions[i - 1]?.day ? v.day : null })))
const grouped = computed(() => props.versions.some(v => v.mark === 'auto'))
const members = (ids: number[] | undefined) => (ids ?? []).flatMap(id => { const m = memberById(id); return m ? [m] : [] }).slice(0, 4)
</script>
<template>
  <DropdownMenu @update:open="o => o && emit('open')">
    <DropdownMenuTrigger as-child>
      <button type="button" class="inline-flex h-7 min-w-0 max-w-full cursor-pointer items-center gap-1.5 rounded-[7px] border border-border-strong bg-main-bg pr-2 pl-2.5 text-[12px] text-text hover:border-accent/60 data-[state=open]:border-accent/60"
        aria-label="Version" data-testid="canvas-version" :data-version="modelValue">
        <span v-if="picked?.mark === 'now'" class="size-2 shrink-0 rounded-full bg-running shadow-[0_0_0_3px_color-mix(in_srgb,var(--running)_22%,transparent)]" aria-hidden="true" />
        <span class="min-w-0 truncate">{{ picked?.label }}</span>
        <span v-if="picked?.mark === 'now' && picked.sub" class="shrink-0 text-muted">· {{ picked.sub }}</span>
        <ChevronDown :size="12" class="shrink-0 text-muted" aria-hidden="true" />
      </button>
    </DropdownMenuTrigger>
    <DropdownMenuContent align="start" class="thin-scrollbar max-h-[min(520px,70vh)] w-[340px] max-w-[calc(100vw-24px)] overflow-y-auto" data-testid="canvas-versions">
      <template v-for="{ v, day } in rows" :key="v.version">
        <DropdownMenuLabel v-if="day" class="pt-2 pb-0.5 text-[11.5px] font-semibold text-muted">{{ day }}</DropdownMenuLabel>
        <DropdownMenuItem class="grid grid-cols-[22px_minmax(0,1fr)_auto] items-center gap-x-2 gap-y-0.5 py-1.5" :class="v.version === modelValue && 'bg-accent-dim'"
          data-testid="canvas-version-item" :data-version="v.version" :data-mark="v.mark" @select="emit('update:modelValue', v.version)">
          <span class="row-span-2 grid size-[22px] place-items-center text-muted" aria-hidden="true">
            <span v-if="v.mark === 'now'" class="size-2 rounded-full bg-running shadow-[0_0_0_3px_color-mix(in_srgb,var(--running)_22%,transparent)]" />
            <Bookmark v-else-if="v.mark === 'named'" :size="14" />
            <History v-else-if="v.mark === 'auto'" :size="14" />
          </span>
          <span class="min-w-0 truncate text-[13px] font-medium" data-testid="canvas-version-label">{{ v.label }}</span>
          <Check v-if="v.version === modelValue" :size="14" class="text-accent-text" aria-hidden="true" /><span v-else />
          <span v-if="v.sub" class="col-span-2 col-start-2 flex min-w-0 items-center gap-1.5 text-[12px] text-muted">
            <span v-if="v.mark === 'auto' && members(v.by).length" class="flex shrink-0 -space-x-1"><MemberAvatar v-for="m in members(v.by)" :key="m.id" :member="m" size="xs" class="ring-2 ring-card-bg" /></span>
            <span class="min-w-0 truncate">{{ v.sub }}</span>
          </span>
        </DropdownMenuItem>
      </template>
      <p v-if="grouped" class="m-0 mt-1 border-t border-border px-2.5 pt-2 pb-1.5 text-[12px] text-muted" data-testid="canvas-versions-rule">
        A version is everything changed until nobody has touched it for 5 minutes, or 30 minutes of steady work.
      </p>
    </DropdownMenuContent>
  </DropdownMenu>
</template>
