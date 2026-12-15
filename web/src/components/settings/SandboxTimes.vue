<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { get, put, ApiError } from '../../api'
import Field from '../FormField.vue'
import { Button } from '@/components/ui/button'
import { ErrorNote } from '@/components/ui/error-note'
import { Spinner } from '@/components/ui/spinner'

// Where agents run › Sandboxes (moved from Server settings): how long an idle sandbox keeps running before it stops (its volume is kept), and how
// long a done thread's stopped sandbox keeps its volume.
interface S { sandboxes: { idleSeconds: number; retentionSeconds: number } }
const s = ref<S | null>(null), error = ref(''), saved = ref(false), busy = ref(false)
const idle = ref('900'), keep = ref('604800')
onMounted(async () => {
  try {
    s.value = await get('/settings/server')
    idle.value = String(s.value!.sandboxes.idleSeconds); keep.value = String(s.value!.sandboxes.retentionSeconds)
  } catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' }
})
const span = (n: number) => n >= 86400 && n % 86400 === 0 ? `${n / 86400} day${n === 86400 ? '' : 's'}` : n >= 3600 && n % 3600 === 0 ? `${n / 3600} hour${n === 3600 ? '' : 's'}` : n >= 60 && n % 60 === 0 ? `${n / 60} minute${n === 60 ? '' : 's'}` : `${n} seconds`
const idleLabel = computed(() => span(Number(idle.value)))
const keepLabel = computed(() => span(Number(keep.value)))
async function saveIdle() {
  error.value = ''; saved.value = false; busy.value = true
  try { await put('/settings/sandboxes', { idleSeconds: Number(idle.value), retentionSeconds: Number(keep.value) }); saved.value = true; s.value = await get('/settings/server') }
  catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' } finally { busy.value = false }
}
</script>
<template>
  <section data-testid="settings-sandboxes">
    <h3 class="m-0 mb-1 text-[11px] font-semibold tracking-[0.05em] text-muted uppercase">Sandboxes</h3>
    <Spinner v-if="!s && !error" />
    <template v-if="s">
      <p class="mt-0 text-[13px] text-muted">A sandbox with nothing to do stops after this long. Its volume stays, so the thread's next message picks up where it left off.</p>
      <div class="flex items-end gap-3">
        <div class="w-56"><Field name="idleSeconds" label="Stop when idle for (seconds)" v-model="idle" type="number" /></div>
        <span class="mb-5 text-[13px] text-muted">{{ idleLabel }}</span>
      </div>
      <p class="mt-1 mb-1 text-[13px] text-muted">When a thread is done, its stopped sandbox keeps its volume this long. Then the volume is deleted, and the thread's branch with it unless the branch has changes.</p>
      <div class="flex flex-wrap items-end gap-3">
        <div class="w-56"><Field name="retentionSeconds" label="Keep a done thread's volume for (seconds)" v-model="keep" type="number" /></div>
        <span class="mb-5 text-[13px] text-muted">{{ keepLabel }}</span>
        <span v-if="saved" class="mb-5 ml-auto text-[13px] text-running-text" data-testid="idle-saved">Saved.</span>
        <Button class="mb-3" :class="!saved && 'ml-auto'" data-testid="save-idle" :disabled="busy || !(Number(idle) >= 5) || !(Number(keep) >= 5)" @click="saveIdle">Save</Button>
      </div>
    </template>
    <ErrorNote v-if="error" :message="error" class="mt-3" />
  </section>
</template>
