import { ref, watch, type Ref } from 'vue'
import { get, ApiError } from './api'
import type { MachineSignIn, ProviderKind } from './modelProviders'

/** Whether a kind reads a sign-in on the server's machine instead of a key (your Copilot plan, on this machine). */
export const readsASignIn = (k: ProviderKind | undefined) => !!k && !k.needsKey && !k.needsAddress

/** For the add screens: whose sign-in the server's machine has for the kind picked (read again with load(), "Check again"); null for a kind
 *  that takes a key. */
export function useMachineSignIn(kind: Ref<ProviderKind | undefined>) {
  const signIn = ref<MachineSignIn | null>(null), loading = ref(false), error = ref('')
  async function load() {
    const k = kind.value
    if (!readsASignIn(k)) { signIn.value = null; return }
    loading.value = true; error.value = ''
    try { const found = await get<MachineSignIn>(`/settings/models/kinds/${k!.id}/sign-in`); if (kind.value?.id === k!.id) signIn.value = found }
    catch (e) { error.value = e instanceof ApiError ? e.message : 'Try again.' } finally { loading.value = false }
  }
  watch(() => kind.value?.id, () => { signIn.value = null; load() }, { immediate: true })
  return { signIn, loading, error, load }
}
