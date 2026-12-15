<script setup lang="ts">
import { ChevronLeft } from 'lucide-vue-next'
import { useRouter } from 'vue-router'
import { isPhone } from '../../layout'
import { Button } from '@/components/ui/button'

// One page in Settings (the prototype, mockups/cowork/settings.html): a one-line header with the page's name and its own buttons on the
// right, then the page's title, what it's for, and its content, up to 820px wide (1080px for a wide one, such as New agent with its summary beside it). On a phone the header starts with a button back to the
// list. What used to be a dialog's footer (Back, Save) ends the content. A page inside a section (an agent's) has a crumb back to it on a
// computer, and may draw its own head in place of the title and description.
defineProps<{ title: string; description?: string; heading?: string; crumb?: { label: string; path: string }; wide?: boolean }>()
const router = useRouter()
</script>
<template>
  <section class="flex min-h-0 min-w-0 flex-1 flex-col" :aria-label="title" data-testid="settings-page">
    <header class="flex h-12 shrink-0 items-center gap-2.5 border-b border-border px-3 sm:px-4">
      <Button v-if="isPhone" variant="toolbar-icon" size="toolbar-lg" :aria-label="`Back to ${crumb?.label ?? 'settings'}`" data-testid="settings-list-back" @click="router.push(crumb?.path ?? '/settings')"><ChevronLeft :size="18" /></Button>
      <span v-if="crumb && !isPhone" class="shrink-0 text-[14px] text-muted"><button type="button" class="cursor-pointer border-0 bg-transparent p-0 text-muted hover:text-text" data-testid="settings-crumb" @click="router.push(crumb.path)">{{ crumb.label }}</button> /</span>
      <h2 class="m-0 truncate text-[14px] font-medium" data-testid="settings-page-title">{{ heading ?? title }}</h2>
      <span v-if="$slots.actions" class="ml-auto flex shrink-0 items-center gap-2"><slot name="actions" /></span>
    </header>
    <div class="thin-scrollbar min-h-0 flex-1 overflow-auto px-4 pt-[22px] pb-12 sm:px-7">
      <div :class="wide ? 'max-w-[1080px]' : 'max-w-[820px]'">
        <slot v-if="$slots.head" name="head" />
        <template v-else>
          <h1 class="m-0 mb-1 text-[19px] font-[650] tracking-[-0.01em]">{{ title }}</h1>
          <p v-if="description || $slots.description" class="m-0 mb-[18px] max-w-[680px] text-[13.5px] text-muted" data-testid="settings-page-description"><slot name="description">{{ description }}</slot></p>
          <div v-else class="mb-[18px]" />
        </template>
        <slot />
        <div v-if="$slots.footer" class="mt-5 flex justify-end gap-2 border-t border-border pt-4"><slot name="footer" /></div>
      </div>
    </div>
  </section>
</template>
