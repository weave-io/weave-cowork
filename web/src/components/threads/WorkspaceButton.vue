<script setup lang="ts">
import { computed } from 'vue'
import { GitBranch, ChevronDown, Copy } from 'lucide-vue-next'
import type { ThreadAgent } from '../../types'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuLabel, DropdownMenuSeparator, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'
import { where } from './session'

// The thread's workspace in its header (the refresh's one-line header): the branch it works on, as a button whose menu says where each agent
// works and copies its branch. Compact (the quick look) shows only the icon; the branch is in its tooltip.
const props = defineProps<{ agents: ThreadAgent[]; compact?: boolean }>()
const withBranch = computed(() => props.agents.filter(a => a.workspace?.branch))
const first = computed(() => withBranch.value[0]?.workspace?.branch ?? '')
const tip = computed(() => withBranch.value.map(a => `@${a.handle}: ${a.workspace!.branch}`).join('\n'))
const copy = (text: string) => navigator.clipboard?.writeText(text).catch(() => {})
</script>
<template>
  <DropdownMenu v-if="withBranch.length">
    <DropdownMenuTrigger as-child>
      <button type="button" class="flex h-7 min-w-0 shrink cursor-pointer items-center gap-1.5 rounded-btn border-0 bg-transparent px-2 text-muted transition-colors hover:bg-text/6 hover:text-text data-[state=open]:bg-text/6 data-[state=open]:text-text"
        :class="compact ? 'w-7 justify-center px-0' : 'max-w-[260px]'" :title="tip" :aria-label="`Branch ${first}`" data-testid="session-branch">
        <GitBranch :size="14" class="shrink-0" aria-hidden="true" />
        <template v-if="!compact">
          <span class="truncate font-mono text-[12px]">{{ first }}</span>
          <span v-if="withBranch.length > 1" class="shrink-0 text-[12px]">+{{ withBranch.length - 1 }}</span>
          <ChevronDown :size="13" class="shrink-0" aria-hidden="true" />
        </template>
      </button>
    </DropdownMenuTrigger>
    <DropdownMenuContent align="end" class="w-72">
      <template v-for="(a, i) in withBranch" :key="a.id">
        <DropdownMenuSeparator v-if="i > 0" />
        <DropdownMenuLabel class="text-[12.5px] font-normal tracking-normal normal-case text-muted" data-testid="workspace-where">@{{ a.handle }}<template v-if="where(a)"> · {{ where(a) }}</template></DropdownMenuLabel>
        <DropdownMenuItem data-testid="copy-branch" @select="copy(a.workspace!.branch!)"><Copy /><span class="truncate font-mono text-[12px]">{{ a.workspace!.branch }}</span></DropdownMenuItem>
      </template>
    </DropdownMenuContent>
  </DropdownMenu>
</template>
