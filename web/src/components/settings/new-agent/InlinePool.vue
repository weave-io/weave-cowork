<script setup lang="ts">
import { computed, ref } from 'vue'
import { Copy, Check, Plus } from 'lucide-vue-next'
import { post, ApiError } from '../../../api'
import StatusDot from '../../StatusDot.vue'
import { Button } from '@/components/ui/button'
import { ErrorNote } from '@/components/ui/error-note'
import { Spinner } from '@/components/ui/spinner'

// Add a pool, inside New agent (the prototype's step 6): the same command Where agents run sends (POST /api/pools), then the command to run on the
// pool's machine, waiting here until it connects. The page reads the pools again whenever the server says something changed.
export interface PoolState { id: number; name: string; online: boolean; enrolled: boolean; slots: number; busy: number }
const props = defineProps<{ pools: PoolState[]; prominent?: boolean }>()
const adding = ref<{ poolId: number; name: string; command: string } | null>(null), copied = ref(false), busy = ref(false), error = ref('')
const connected = computed(() => adding.value ? props.pools.find(p => p.id === adding.value!.poolId && p.online) ?? null : null)
async function add() {
  error.value = ''; busy.value = true
  try { adding.value = await post('/pools', {}) } catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' } finally { busy.value = false }
}
async function copy() { try { await navigator.clipboard.writeText(adding.value!.command); copied.value = true } catch { /* http */ } }
</script>
<template>
  <p v-if="connected" class="m-0 mt-2.5 flex items-center gap-2 text-[13px] font-semibold" data-testid="pool-connected"><StatusDot state="online" />{{ connected.name }} is connected with {{ connected.slots }} slots</p>
  <div v-else-if="adding" class="inline-box" data-testid="pool-code">
    <b class="text-[13.5px]">Add a pool</b>
    <p class="m-0 mt-1 mb-2.5 text-[13px] text-muted">On a Linux machine with rootless podman and the sandbox image, run this. It connects out to CoWork, so nothing needs to reach the machine. The code works once and expires in 10 minutes. <b class="font-medium text-text">--slots</b> is how many sandboxes it runs at once, <b class="font-medium text-text">--memory</b> each one's limit.</p>
    <div class="cmd"><code data-testid="pool-command">{{ adding.command }}</code><Button size="sm" variant="outline" type="button" @click="copy"><Check v-if="copied" :size="14" /><Copy v-else :size="14" />{{ copied ? 'Copied' : 'Copy' }}</Button></div>
    <p class="wait"><StatusDot state="waiting" />Waiting for {{ adding.name }} to connect… Your draft stays here.</p>
  </div>
  <div v-else class="mt-2.5">
    <Button v-if="prominent" size="sm" type="button" data-testid="add-pool" :disabled="busy" @click="add"><Spinner v-if="busy" size="sm" /><Plus v-else :size="14" />Add a pool now</Button>
    <button v-else type="button" class="lnk" data-testid="add-pool" :disabled="busy" @click="add"><Plus :size="13" />Add another pool</button>
  </div>
  <ErrorNote v-if="error" :message="error" class="mt-2" />
</template>
