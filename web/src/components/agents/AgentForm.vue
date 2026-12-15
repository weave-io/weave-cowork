<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { get, put, ApiError } from '../../api'
import { loadBootstrap } from '../../store'
import Field from '../FormField.vue'
import { Button } from '@/components/ui/button'
import { Switch } from '@/components/ui/switch'
import { ErrorNote } from '@/components/ui/error-note'
import { Spinner } from '@/components/ui/spinner'

// Who an agent is, for its owner or an admin to change: what Edit agent showed, now also an agent's page's Who it is tab. With onCancel (the
// dialog), the form ends with Cancel (Close once saved) beside Save.
const props = defineProps<{ agentId: number; onCancel?: () => void }>()
const emit = defineEmits<{ loaded: [handle: string] }>()
const displayName = ref(''), about = ref(''), instructions = ref(''), harness = ref(''), agentFolder = ref('')
const recordOutput = ref(false)
const teamAgent = ref(false), image = ref(''), model = ref('')
const error = ref(''), busy = ref(false), loaded = ref(false), saved = ref(false)

onMounted(async () => {
  try {
    const a = await get(`/agents/${props.agentId}`)
    displayName.value = a.displayName; about.value = a.about
    instructions.value = a.instructions; harness.value = a.harnessCommand; agentFolder.value = a.agentFolder ?? ''; recordOutput.value = !!a.recordToolOutput
    teamAgent.value = a.placement === 'pool'; image.value = a.image ?? ''; model.value = a.model ?? ''
    loaded.value = true; emit('loaded', a.handle)
  } catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' }
})
async function save() {
  error.value = ''; saved.value = false; busy.value = true
  try {
    await put(`/agents/${props.agentId}`, { displayName: displayName.value, about: about.value, instructions: instructions.value, harnessCommand: harness.value, agentFolder: agentFolder.value, recordToolOutput: recordOutput.value, image: image.value, model: model.value })
    await loadBootstrap(); saved.value = true
  } catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' } finally { busy.value = false }
}
</script>
<template>
  <form v-if="loaded" data-testid="agent-form" @submit.prevent="save">
    <p class="mt-0 mb-3 text-[13px] text-muted">Changes apply to new threads. Threads that already have a session keep the settings they started with.</p>
    <Field name="displayName" label="Display name" v-model="displayName" />
    <Field name="about" label="About" v-model="about" />
    <Field name="instructions" label="Instructions" v-model="instructions" textarea />
    <Field name="harness" label="Harness command" v-model="harness" mono hint="Any harness that speaks ACP: opencode acp, copilot --acp, …" />
    <template v-if="teamAgent">
      <Field name="image" label="Sandbox image" v-model="image" mono hint="What each thread's sandbox starts from." />
      <Field name="model" label="Model" v-model="model" mono hint="What it asks CoWork's gateway for." />
    </template>
    <Field v-else name="agentFolder" label="Agent folder" v-model="agentFolder" mono hint="Where it works on its machine, for threads outside a project." />
    <div class="mb-4 flex items-start gap-3">
      <Switch :model-value="recordOutput" data-testid="record-tool-output" aria-label="Record full tool output" @update:model-value="recordOutput = $event" />
      <div class="text-[13px]">
        <div class="font-medium text-foreground">Record full tool output</div>
        <div class="text-muted">Off: CoWork keeps what each tool was asked to do, how much it printed and a fingerprint of it. On: it also keeps the text (up to 64 kB per call), which can include secrets from where it runs.</div>
      </div>
    </div>
    <ErrorNote v-if="error" :message="error" class="mb-3" />
    <p v-if="saved" class="mt-0 text-[13px] text-running-text" data-testid="agent-saved">Saved. New threads will use these settings.</p>
    <div class="flex justify-end gap-2">
      <Button v-if="onCancel" type="button" variant="outline" @click="onCancel">{{ saved ? 'Close' : 'Cancel' }}</Button>
      <Button type="submit" data-testid="save-agent" :disabled="busy || !harness.trim() || (teamAgent ? !model.trim() : !agentFolder.trim())"><Spinner v-if="busy" size="sm" />Save</Button>
    </div>
  </form>
  <ErrorNote v-else-if="error" :message="error" />
  <Spinner v-else class="my-6" />
</template>
