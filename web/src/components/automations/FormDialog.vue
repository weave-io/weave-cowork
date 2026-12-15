<script setup lang="ts">
import { ref } from 'vue'
import { ClipboardList } from 'lucide-vue-next'
import { post, ApiError } from '../../api'
import type { AutomationAuthor } from '../../automations'
import AppDialog from '../AppDialog.vue'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Textarea } from '@/components/ui/textarea'
import { ErrorNote } from '@/components/ui/error-note'

// A form in a channel (Automations): its questions; filling it in posts the answers as you, and the automation that owns it takes it from there.
const props = defineProps<{ form: AutomationAuthor }>()
const emit = defineEmits<{ close: []; sent: [postId: number] }>()
const answers = ref<string[]>(props.form.form!.questions.map(() => ''))
const error = ref(''), sending = ref(false)
async function send() {
  error.value = ''; sending.value = true
  try { const { postId } = await post(`/automations/${props.form.id}/form`, { answers: answers.value }); emit('sent', postId); emit('close') }
  catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' }
  sending.value = false
}
</script>

<template>
  <AppDialog :title="form.form!.title" description="Your answers post in this channel as you." @close="emit('close')">
    <form class="flex flex-col gap-3" data-testid="form-dialog" @submit.prevent="send">
      <label v-for="(q, i) in form.form!.questions" :key="i" class="flex flex-col gap-1">
        <span class="text-[13px] font-medium">{{ q.label }}<span v-if="!q.required" class="font-normal text-muted"> (optional)</span></span>
        <Textarea v-if="q.long" v-model="answers[i]" :data-question="i" class="min-h-20" />
        <Input v-else v-model="answers[i]" :data-question="i" />
      </label>
      <ErrorNote v-if="error" :message="error" />
      <div class="flex items-center justify-end gap-2 pt-1">
        <span class="mr-auto inline-flex items-center gap-1 text-[12px] text-muted"><ClipboardList :size="13" aria-hidden="true" />A form · {{ form.displayName }}</span>
        <Button type="button" variant="ghost" @click="emit('close')">Cancel</Button>
        <Button type="submit" :disabled="sending" data-testid="form-send">Send</Button>
      </div>
    </form>
  </AppDialog>
</template>
