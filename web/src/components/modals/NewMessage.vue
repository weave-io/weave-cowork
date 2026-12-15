<script setup lang="ts">
import { computed, ref } from 'vue'
import { useRouter } from 'vue-router'
import { post } from '../../api'
import { store, closeModal } from '../../store'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { ErrorNote } from '@/components/ui/error-note'
import AppDialog from '../AppDialog.vue'
import MemberAvatar from '../MemberAvatar.vue'

// New message (everyday conversation, slice 6): one person, or a few. Starting one with the same people again opens the one you have.
const router = useRouter()
const q = ref(''), picked = ref<number[]>([]), error = ref(''), busy = ref(false)
const people = computed(() => store.members.filter(m => m.kind === 'person' && !m.removed && m.id !== store.meId
  && (m.displayName.toLowerCase().includes(q.value.toLowerCase()) || m.handle.includes(q.value.toLowerCase()))))
const toggle = (id: number) => { picked.value = picked.value.includes(id) ? picked.value.filter(x => x !== id) : [...picked.value, id] }
async function start() {
  busy.value = true; error.value = ''
  try { const r = await post<{ id: number }>('/direct', { memberIds: picked.value }); store.channels.some(c => c.id === r.id) || await waitForChannel(r.id); closeModal(); router.push(`/c/${r.id}`) }
  catch (e: any) { error.value = e?.message ?? "Couldn't start it. Try again." }
  finally { busy.value = false }
}
// the channel list learns of a new conversation from the server's bootstrap-changed; wait for it so the page can open it
async function waitForChannel(id: number) { for (let i = 0; i < 40 && !store.channels.some(c => c.id === id); i++) await new Promise(r => setTimeout(r, 50)) }
</script>
<template>
  <AppDialog title="New message" description="To one person, or a few. Only the people in it see it." @close="closeModal">
    <div class="grid gap-2.5">
      <Input v-model="q" placeholder="Find a person" aria-label="Find a person" data-testid="new-message-find" />
      <div class="grid gap-0.5" role="listbox" aria-multiselectable="true" data-testid="new-message-people">
        <button v-for="m in people" :key="m.id" type="button" role="option" :aria-selected="picked.includes(m.id)" :data-person="m.handle"
          class="flex w-full cursor-pointer items-center gap-2.5 rounded-btn border-0 bg-transparent px-2 py-1.5 text-left text-text hover:bg-text/5" @click="toggle(m.id)">
          <MemberAvatar :member="m" size="sm" /><span class="min-w-0 flex-1"><span class="block text-[13.5px] font-medium">{{ m.displayName }}</span><span class="block text-[12px] text-muted">@{{ m.handle }}</span></span>
          <input type="checkbox" :checked="picked.includes(m.id)" tabindex="-1" aria-hidden="true" class="accent-(--accent)" />
        </button>
        <p v-if="!people.length" class="m-0 px-2 py-1.5 text-[13px] text-muted">Nobody by that name.</p>
      </div>
      <ErrorNote v-if="error" :message="error" compact />
    </div>
    <template #footer>
      <Button variant="ghost" @click="closeModal">Cancel</Button>
      <Button :disabled="!picked.length || busy" data-testid="new-message-start" @click="start">{{ picked.length > 1 ? 'Start a group message' : 'Start' }}</Button>
    </template>
  </AppDialog>
</template>
