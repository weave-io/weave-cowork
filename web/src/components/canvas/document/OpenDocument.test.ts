// @vitest-environment jsdom
import { afterEach, describe, expect, test, vi } from 'vitest'
import { createApp, nextTick, type App } from 'vue'
import OpenDocument from './OpenDocument.vue'

vi.mock('@/api', () => ({ get: vi.fn(async () => []), post: vi.fn() }))

// Rosa opens a new document in her thread (40) and chooses what it is: rich text or code. Each choice is a button with words on it, so it is
// as wide as its words; an icon-only size (a fixed square) would let "Rich text (Markdown)" spill over its neighbour.
let app: App | null = null
afterEach(() => { app?.unmount(); app = null; document.body.innerHTML = '' })

async function openADocumentIn(threadId: number) {
  const host = document.createElement('div'); document.body.append(host)
  app = createApp(OpenDocument, { threadId }); app.mount(host)
  await nextTick()
  return (testId: string) => document.querySelector<HTMLButtonElement>(`[data-testid=${testId}]`)!
}

describe('Open a document', () => {
  test.each(['open-document-rich', 'open-document-code'])('the %s choice is sized to its words, not a fixed icon square', async testId => {
    const choice = await openADocumentIn(40)

    expect(choice(testId).className).not.toMatch(/(^|\s)size-\d/)
  })
})
