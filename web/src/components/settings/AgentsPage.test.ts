// @vitest-environment jsdom
import { afterEach, describe, expect, test } from 'vitest'
import { createApp, nextTick, type App } from 'vue'
import { createRouter, createMemoryHistory, type Router } from 'vue-router'
import AgentsPage from './AgentsPage.vue'
import { store } from '../../store'
import type { Member } from '../../types'

// Settings › Agents: each agent's row opens its page, where what it may do, where it runs, who it is and its activity are.
let app: App | null = null
afterEach(() => { app?.unmount(); app = null; store.members = []; document.body.innerHTML = '' })

const alex: Member = { id: 1, kind: 'person', handle: 'alex', displayName: 'Alex', removed: false, role: 'admin', ownerId: null, about: null, online: true,
  harnessCommand: null, agentFolder: null, runnerHost: null, connected: false }
const reviewer: Member = { ...alex, id: 18, kind: 'agent', handle: 'reviewer', displayName: 'reviewer', role: null, ownerId: alex.id, online: false,
  harnessCommand: ['opencode', 'acp'], placement: 'runner', connected: true, agentFolder: '/home/alex/checkout-app', runnerHost: 'alex-laptop' }

async function agentsPageAsAlex(): Promise<Router> {
  Object.assign(store, { meId: alex.id, isAdmin: true, members: [alex, reviewer] })
  const router = createRouter({ history: createMemoryHistory(), routes: [{ path: '/:p(.*)*', component: { template: '<div />' } }] })
  await router.push('/settings/agents')
  const host = document.createElement('div'); document.body.append(host)
  app = createApp(AgentsPage).use(router); app.mount(host); await nextTick()
  return router
}

describe('Settings › Agents', () => {
  test("an agent's row opens its page", async () => {
    const router = await agentsPageAsAlex()

    const opened = new Promise(r => router.afterEach(r))
    document.querySelector<HTMLButtonElement>('[data-agent=reviewer] [data-testid=open-agent]')!.click()
    await opened

    expect(router.currentRoute.value.path).toBe('/settings/agents/reviewer')
  })
})
