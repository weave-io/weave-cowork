// @vitest-environment jsdom
import { afterEach, describe, expect, test } from 'vitest'
import { createApp, defineComponent, h, nextTick, type App } from 'vue'
import { createRouter, createMemoryHistory, type Router } from 'vue-router'
import Term from './Term.vue'
import { store } from '../../../store'

// A settled word explained where it first appears: the word opens a card with what it means and, when you may open it, a link to where it is.
let app: App | null = null
afterEach(() => { app?.unmount(); app = null; store.isAdmin = false; document.body.innerHTML = '' })

async function aSentenceWith(term: 'pool' | 'machine', { admin }: { admin: boolean }): Promise<Router> {
  store.isAdmin = admin
  const router = createRouter({ history: createMemoryHistory(), routes: [{ path: '/:p(.*)*', component: { template: '<div />' } }] })
  await router.push('/settings/get-started')
  const host = document.createElement('div'); document.body.append(host)
  app = createApp(defineComponent(() => () => h('p', ['A ', h(Term, { term }, () => term), ' starts a sandbox.']))).use(router)
  app.mount(host); await nextTick()
  return router
}
async function openIt(term: string) {
  document.querySelector<HTMLButtonElement>(`[data-term=${term}]`)!.click()
  await nextTick(); await nextTick()
  return document.querySelector<HTMLElement>('[data-testid=term-card]')
}

describe('Term', () => {
  test('a click shows what the word means', async () => {
    await aSentenceWith('pool', { admin: true })

    const card = await openIt('pool')

    expect(card?.textContent).toContain('starts a sandbox for each thread of a team agent')
  })

  test('the card is a dialog named for the word', async () => {
    await aSentenceWith('pool', { admin: true })

    const card = await openIt('pool')

    expect([card?.getAttribute('role'), card?.getAttribute('aria-label')]).toEqual(['dialog', 'Pool'])
  })

  test('its link goes to where the thing is', async () => {
    const router = await aSentenceWith('pool', { admin: true })
    await openIt('pool')

    const went = new Promise(r => router.afterEach(r))
    document.querySelector<HTMLButtonElement>('[data-testid=term-link]')!.click()
    await went

    expect(router.currentRoute.value.path).toBe('/settings/where-agents-run')
  })

  test('has no link to a page only admins open, for someone who isn’t an admin', async () => {
    await aSentenceWith('pool', { admin: false })

    await openIt('pool')

    expect(document.querySelector('[data-testid=term-link]')).toBeNull()
  })

  test('links a machine to Your machines, for someone who isn’t an admin', async () => {
    await aSentenceWith('machine', { admin: false })

    await openIt('machine')

    expect(document.querySelector('[data-testid=term-link]')?.textContent).toBe('Your machines')
  })
})
