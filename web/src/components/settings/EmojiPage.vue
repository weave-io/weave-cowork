<script setup lang="ts">
import { ref } from 'vue'
import { del, ApiError } from '../../api'
import { store, loadBootstrap } from '../../store'
import { toast } from '../../toast'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { ErrorNote } from '@/components/ui/error-note'
import SettingsPage from './SettingsPage.vue'

// Settings › Emoji (was the server menu's Emoji): the server's own emoji (everyday conversation, slice 12). An admin adds a small image with a name, and anyone reacts with it as :name:.
const name = ref(''), file = ref<File | null>(null), error = ref(''), busy = ref(false), input = ref<HTMLInputElement | null>(null)
const picked = (e: Event) => { file.value = (e.target as HTMLInputElement).files?.[0] ?? null; if (file.value && !name.value) name.value = file.value.name.replace(/\.[^.]+$/, '').toLowerCase().replace(/[^a-z0-9_-]+/g, '-') }
async function add() {
  if (!file.value) return
  busy.value = true; error.value = ''
  try {
    const form = new FormData(); form.append('name', name.value); form.append('file', file.value, file.value.name)
    const res = await fetch('/api/emoji', { method: 'POST', body: form, credentials: 'same-origin' })
    const data = await res.json().catch(() => null)
    if (!res.ok) throw new ApiError(res.status, data?.error ?? 'Try again.', [])
    toast(`:${name.value}: added.`); name.value = ''; file.value = null; if (input.value) input.value.value = ''; await loadBootstrap()
  } catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' } finally { busy.value = false }
}
async function remove(n: string) { await del(`/emoji/${n}`); toast(`:${n}: removed.`); await loadBootstrap() }
</script>
<template>
  <SettingsPage title="Emoji" :description="`${store.serverName}'s own emoji. Anyone can react with them; reactions already added keep showing until the emoji is removed.`">
    <div class="grid gap-3">
      <div v-if="store.customEmoji.length" class="grid gap-1" data-testid="emoji-list">
        <div v-for="n in store.customEmoji" :key="n" class="flex items-center gap-2.5 rounded-btn px-1 py-1 text-[13.5px]" :data-emoji-name="n">
          <img :src="`/api/emoji/${n}`" :alt="`:${n}:`" class="size-6 object-contain" /><span class="font-mono text-[12.5px]">:{{ n }}:</span>
          <Button size="sm" variant="ghost" class="ml-auto" @click="remove(n)">Remove</Button>
        </div>
      </div>
      <p v-else class="m-0 text-[13px] text-muted">None yet.</p>
      <div class="grid gap-2 rounded-card border border-border p-3">
        <div class="text-[12.5px] font-medium text-muted">Add one: a PNG, GIF or WebP, 256 KB at most</div>
        <input ref="input" type="file" accept="image/png,image/gif,image/webp" data-testid="emoji-file" class="text-[13px]" @change="picked" />
        <Input v-model="name" placeholder="shipit" aria-label="Name" data-testid="emoji-name" />
        <ErrorNote v-if="error" :message="error" compact />
        <div><Button size="sm" :disabled="busy || !file || !name.trim()" data-testid="emoji-add" @click="add">Add :{{ name || 'name' }}:</Button></div>
      </div>
    </div>
  </SettingsPage>
</template>
