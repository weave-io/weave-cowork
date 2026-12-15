import { ref } from 'vue'

/** A one-line confirmation at the bottom of the page ("Saved to Later."), gone after a few seconds. */
export const toastText = ref<string | null>(null)
let timer: ReturnType<typeof setTimeout> | null = null
export function toast(text: string) {
  toastText.value = text
  if (timer) clearTimeout(timer)
  timer = setTimeout(() => { toastText.value = null; timer = null }, 3200)
}
