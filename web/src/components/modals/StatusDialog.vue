<script setup lang="ts">
import { computed, ref } from 'vue'
import { put, del } from '../../api'
import { store, me, closeModal } from '../../store'
import { statusPresets } from '../../status'
import { toast } from '../../toast'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { ErrorNote } from '@/components/ui/error-note'
import AppDialog from '../AppDialog.vue'

// Set a status (everyday conversation, slice 12): shown next to your name, in the member list and wherever someone waits on you or your agent.
const now = new Date()
const presets = statusPresets(now)
const current = me.value?.personStatus
const emoji = ref(current?.emoji ?? ''), text = ref(current?.text ?? ''), until = ref<number | null>(current?.until ?? null)
const clear = ref<'today' | 'two' | 'week' | 'never' | 'date'>(current?.until ? 'date' : 'never'), date = ref(current?.until ? new Date(current.until).toISOString().slice(0, 10) : '')
const error = ref(''), busy = ref(false)
// a preset says when it clears: tonight (meetings, off sick), in two hours (focusing), or on a date you pick (on leave)
function pick(p: { emoji: string; text: string; until: number | null }) { emoji.value = p.emoji; text.value = p.text; until.value = p.until; clear.value = p.until == null ? 'date' : p.until - now.getTime() <= 2 * 3600_000 ? 'two' : 'today'; date.value = '' }
const myAgents = computed(() => store.members.filter(m => m.kind === 'agent' && !m.removed && m.ownerId === store.meId))
const clearAt = computed(() => {
  if (clear.value === 'never') return null
  if (clear.value === 'today') return new Date(now.getFullYear(), now.getMonth(), now.getDate() + 1).getTime()
  if (clear.value === 'two') return now.getTime() + 2 * 3600_000
  if (clear.value === 'week') return new Date(now.getFullYear(), now.getMonth(), now.getDate() + 7).getTime()
  return date.value ? new Date(date.value + 'T23:59:00').getTime() : null
})
async function save() {
  busy.value = true; error.value = ''
  try { await put('/me/status', { emoji: emoji.value || null, text: text.value, until: clearAt.value }); toast('Status set.'); closeModal() }
  catch (e: any) { error.value = e?.message ?? 'Try again.' } finally { busy.value = false }
}
async function remove() { await del('/me/status'); toast('Status cleared.'); closeModal() }
</script>
<template>
  <AppDialog title="Set a status" description="Shown next to your name, in the member list and wherever someone waits on you or your agent." @close="closeModal">
    <div class="grid gap-3">
      <div class="flex gap-2"><Input v-model="emoji" class="w-14 text-center" aria-label="Emoji" placeholder="😀" data-testid="status-emoji" /><Input v-model="text" placeholder="What's your status?" aria-label="Status" data-testid="status-text" /></div>
      <div class="grid grid-cols-2 gap-1.5 max-sm:grid-cols-1">
        <button v-for="p in presets" :key="p.text" type="button" class="flex cursor-pointer items-center gap-2 rounded-btn border px-2.5 py-1.5 text-left text-[13px]"
          :class="text === p.text ? 'border-accent bg-accent-dim' : 'border-border-strong bg-transparent hover:bg-text/5'" :data-preset="p.text" @click="pick(p)"><span>{{ p.emoji }}</span>{{ p.text }}</button>
      </div>
      <label class="grid gap-1 text-[12.5px]"><span class="font-medium text-muted">Clear it</span>
        <select v-model="clear" class="h-9 rounded-btn border border-input bg-card-bg px-2.5 text-[13.5px] text-text" data-testid="status-clear">
          <option value="today">Today</option><option value="two">In 2 hours</option><option value="week">In a week</option><option value="date">On a date</option><option value="never">Don't clear</option>
        </select>
        <Input v-if="clear === 'date'" v-model="date" type="date" aria-label="Clear on" data-testid="status-date" />
      </label>
      <div v-if="myAgents.length" class="rounded-btn bg-text/4 px-2.5 py-2 text-[12.5px] text-muted" data-testid="status-agents">
        <b class="font-medium text-text">{{ myAgents.map(a => a.displayName).join(', ') }}: {{ myAgents.length === 1 ? 'its' : 'their' }} asks wait for you</b>, since only you answer for {{ myAgents.length === 1 ? 'it' : 'them' }}. Anyone waiting sees your status, and until when.
      </div>
      <ErrorNote v-if="error" :message="error" compact />
    </div>
    <template #footer>
      <Button v-if="current" variant="ghost" class="mr-auto" data-testid="status-remove" @click="remove">Clear status</Button>
      <Button variant="ghost" @click="closeModal">Cancel</Button>
      <Button :disabled="busy || !text.trim() || (clear === 'date' && !date)" data-testid="status-save" @click="save">Save</Button>
    </template>
  </AppDialog>
</template>
