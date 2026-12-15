<script setup lang="ts">
import { computed } from 'vue'
import { Clock } from 'lucide-vue-next'
import { memberById, loadUnread } from '../../store'
import { later, loadSaved, dueLabel, presets, moveReminder, cancelReminder } from '../../later'
import { toast } from '../../toast'
import { Button } from '@/components/ui/button'
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from '@/components/ui/dropdown-menu'

// A reminder an agent set for you in this thread (everyday conversation, slice 9): only you see it, here and in Later; you can move it or
// cancel it. An agent may remind only whoever gave it the work.
const props = defineProps<{ rootId: number }>()
const mine = computed(() => later.reminders.filter(r => r.threadRoot === props.rootId && memberById(r.setBy)?.kind === 'agent'))
async function act(p: Promise<unknown>, said: string) { try { await p; toast(said); await loadSaved(); loadUnread() } catch { toast("That didn't work. Try again.") } }
</script>
<template>
  <div v-for="r in mine" :key="r.id" class="my-1.5 ml-[54px] grid max-w-[560px] gap-1.5 rounded-card border border-border-strong bg-card-bg px-3 py-2.5 text-[13px]" data-testid="agent-reminder">
    <div class="flex flex-wrap items-center gap-1.5 text-[12.5px] text-muted"><Clock :size="13" aria-hidden="true" /><b class="font-medium text-text">Reminder for you</b>· set by {{ memberById(r.setBy)?.displayName }}<span class="ml-auto">{{ dueLabel(r.dueAt, new Date()) }}</span></div>
    <div class="text-[13.5px]">{{ r.note }}</div>
    <div class="text-[12.5px] text-muted">Only you see this. It's in Later, and comes back in Activity when it's due.</div>
    <div class="flex flex-wrap gap-1.5">
      <DropdownMenu><DropdownMenuTrigger as-child><Button size="sm" variant="outline">Change time</Button></DropdownMenuTrigger>
        <DropdownMenuContent><DropdownMenuItem v-for="t in presets(new Date())" :key="t.label" @select="act(moveReminder(r.id, t.at), `Moved to ${dueLabel(t.at, new Date())}.`)">{{ t.label }}</DropdownMenuItem></DropdownMenuContent></DropdownMenu>
      <Button size="sm" variant="ghost" data-testid="agent-reminder-cancel" @click="act(cancelReminder(r.id), 'Reminder cancelled.')">Cancel it</Button>
    </div>
  </div>
</template>
