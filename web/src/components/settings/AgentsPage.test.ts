// @vitest-environment jsdom
import { afterEach, describe, expect, test } from 'vitest'
import { createApp, nextTick, type App } from 'vue'
import { createRouter, createMemoryHistory, type Router } from 'vue-router'
import AgentsPage from './AgentsPage.vue'
import { store } from '../../store'
import type { Member } from '../../types'
import { inYourProjects } from '../../agentsYouSee'

// Settings › Agents: each agent's row opens its page, where what it may do, where it runs, who it is and its activity are.
let app: App | null = null
afterEach(() => { app?.unmount(); app = null; store.members = []; store.projects = []; inYourProjects.value = null; document.body.innerHTML = '' })

const alex: Member = { id: 1, kind: 'person', handle: 'alex', displayName: 'Alex', removed: false, role: 'admin', ownerId: null, about: null, online: true,
  harnessCommand: null, agentFolder: null, runnerHost: null, connected: false }
const reviewer: Member = { ...alex, id: 18, kind: 'agent', handle: 'reviewer', displayName: 'reviewer', role: null, ownerId: alex.id, online: false,
  harnessCommand: ['opencode', 'acp'], placement: 'runner', connected: true, agentFolder: '/home/alex/checkout-app', runnerHost: 'alex-laptop' }

const sam: Member = { ...alex, id: 3, handle: 'sam', displayName: 'Sam', role: 'member' }
const scribe: Member = { ...reviewer, id: 19, handle: 'scribe', displayName: 'scribe', ownerId: sam.id }
const researcher: Member = { ...reviewer, id: 20, handle: 'researcher', displayName: 'researcher', placement: 'pool', harnessCommand: null, agentFolder: null, runnerHost: null }

async function agentsPageAsAlex(): Promise<Router> {
  Object.assign(store, { meId: alex.id, isAdmin: true, members: [alex, reviewer] })
  return mount()
}
// Sam is in no project here, so sees only Sam's own agents
async function agentsPageAsSam(): Promise<Router> {
  Object.assign(store, { meId: sam.id, isAdmin: false, members: [alex, sam, reviewer, scribe, researcher], projects: [] })
  return mount()
}
async function mount(): Promise<Router> {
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

  test('someone who isn’t an admin sees their own agents, not everyone’s', async () => {
    await agentsPageAsSam()

    expect([...document.querySelectorAll('[data-agent]')].map(e => e.getAttribute('data-agent'))).toEqual(['scribe'])
  })

  test('Team narrows the list to team agents', async () => {
    Object.assign(store, { meId: alex.id, isAdmin: true, members: [alex, reviewer, researcher] })
    await mount()

    document.querySelector<HTMLButtonElement>('[data-filter=team]')!.click(); await nextTick()

    expect([...document.querySelectorAll('[data-agent]')].map(e => e.getAttribute('data-agent'))).toEqual(['researcher'])
  })
})
