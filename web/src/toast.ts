import { ref } from 'vue'

/** A one-line confirmation at the bottom of the page ("Saved to Later."), gone after a few seconds. With an action ("Forgot it. Undo"), it stays a
 * little longer and the action runs once, then the toast goes. */
export const toastText = ref<string | null>(null)
export const toastAction = ref<{ label: string; run: () => void } | null>(null)
let timer: ReturnType<typeof setTimeout> | null = null
export function toast(text: string, action?: { label: string; run: () => void }) {
  toastText.value = text
  toastAction.value = action ?? null
  if (timer) clearTimeout(timer)
  timer = setTimeout(() => { toastText.value = null; toastAction.value = null; timer = null }, action ? 6000 : 3200)
}
/** Runs the toast's action and closes it. */
export function runToastAction() {
  const a = toastAction.value
  toastText.value = null; toastAction.value = null
  if (timer) { clearTimeout(timer); timer = null }
  a?.run()
}
