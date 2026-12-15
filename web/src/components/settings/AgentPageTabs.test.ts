// @vitest-environment jsdom
import { afterEach, describe, expect, test, vi } from 'vitest'
import { createApp, nextTick, type App, type Component } from 'vue'
import { createRouter, createMemoryHistory } from 'vue-router'
import AgentAccess from './AgentAccess.vue'
import AgentWhere from './AgentWhere.vue'
import { store } from '../../store'
import type { Member, Project } from '../../types'

// An agent's page in Settings: What it may do (an Everywhere card, a card per project it's in, and "Enable in" a project you can see that it
// isn't in, for whoever may add it there) and Where it runs. Alex is an admin; Sam a contributor who leads docs-site.
let app: App | null = null
afterEach(() => { app?.unmount(); app = null; Object.assign(store, { members: [], projects: [] }); document.body.innerHTML = ''; vi.unstubAllGlobals() })

const person = (id: number, handle: string, role: Member['role']): Member => ({ id, kind: 'person', handle, displayName: handle[0].toUpperCase() + handle.slice(1), removed: false,
  role, ownerId: null, about: null, online: true, harnessCommand: null, agentFolder: null, runnerHost: null, connected: false })
const alex = person(1, 'alex', 'admin'), sam = person(3, 'sam', 'member')
const anAgent = (handle: string, more: Partial<Member>): Member => ({ ...alex, id: 30, kind: 'agent', handle, displayName: handle, role: null,
  ownerId: alex.id, online: true, harnessCommand: ['opencode', 'acp'], ...more })
const researcherTeamAgent = () => anAgent('researcher', { id: 31, placement: 'pool', connected: true, image: 'cowork-sandbox-opencode:2.4.1', model: 'claude-haiku-4.5' })
const samsScribe = () => anAgent('scribe', { id: 32, ownerId: sam.id, placement: 'runner', connected: true, agentFolder: '/home/sam/notes', runnerHost: 'sam-desktop' })
const project = (id: number, name: string, role: Project['role'], canEdit: boolean): Project => ({ id, name, about: '', role, canEdit })
const checkoutApp = project(1, 'checkout-app', 'member', false), docsSite = project(2, 'docs-site', 'lead', true)
const enabledInCheckoutApp = [{ id: 1, name: 'checkout-app', leads: ['Rosa'], takesWorkFrom: 'members',
  boundary: { project: { id: 1, name: 'checkout-app' }, agent: {}, takesWorkFrom: 'members', inProject: true, sandboxed: true, note: '', warning: '',
    lines: [{ key: 'sees', label: 'Sees', text: "checkout-app's channels (#checkout-app) and the threads it's in." }] } }]

/** The server, as fetch sees it: GET answers by path, and every request is kept. */
function aServer(answers: Record<string, unknown>) {
  const requests: { method: string; path: string }[] = []
  vi.stubGlobal('fetch', vi.fn(async (url: string, init?: RequestInit) => {
    const path = url.replace(/^\/api/, ''); requests.push({ method: init?.method ?? 'GET', path })
    return new Response(JSON.stringify(answers[path] ?? { ok: true }), { status: 200 })
  }))
  return requests
}
async function show(part: Component, agent: Member, as: Member, projects: Project[]) {
  Object.assign(store, { meId: as.id, isAdmin: as.role === 'admin', members: [alex, sam, agent], projects })
  const host = document.createElement('div'); document.body.append(host)
  app = createApp(part, { agent }).use(createRouter({ history: createMemoryHistory(), routes: [{ path: '/:p(.*)*', component: { template: '<div />' } }] }))
  app.mount(host)
  await vi.waitFor(() => expect(document.querySelector('[data-testid=agent-access] .my-6, [data-testid=agent-access] [role=status]')).toBeNull())
  await nextTick()
}
const card = (name: string) => document.querySelector(`[data-project="${name}"]`)
const text = (el: Element | null) => el?.textContent?.replace(/\s+/g, ' ').trim()

describe("An agent's page › What it may do", () => {
  test('a project the agent is enabled in shows its boundary there', async () => {
    aServer({ '/agents/31/projects': enabledInCheckoutApp })

    await show(AgentAccess, researcherTeamAgent(), alex, [checkoutApp])

    expect(text(card('checkout-app')!.querySelector('[data-line=sees]'))).toBe("checkout-app's channels (#checkout-app) and the threads it's in.")
  })

  test('a project you can see that it isn’t in says so', async () => {
    aServer({ '/agents/31/projects': enabledInCheckoutApp })

    await show(AgentAccess, researcherTeamAgent(), alex, [checkoutApp, docsSite])

    expect(card('docs-site')!.getAttribute('data-enabled')).toBe('false')
  })

  test('an admin may enable it in a project it isn’t in', async () => {
    aServer({ '/agents/31/projects': [] })

    await show(AgentAccess, researcherTeamAgent(), alex, [project(2, 'docs-site', null, true)])

    expect(text(card('docs-site')!.querySelector('[data-testid=enable-in-project]'))).toBe('Enable in docs-site')
  })

  test('the lead of a project may enable their own agent there', async () => {
    aServer({ '/agents/32/projects': [] })

    await show(AgentAccess, samsScribe(), sam, [docsSite])

    expect(card('docs-site')!.querySelector('[data-testid=enable-in-project]')).not.toBeNull()
  })

  test('a lead may not enable someone else’s agent, as the server would refuse it', async () => {
    aServer({ '/agents/31/projects': [] })

    await show(AgentAccess, researcherTeamAgent(), sam, [docsSite])

    expect(card('docs-site')!.querySelector('[data-testid=enable-in-project]')).toBeNull()
  })

  test('a contributor may not enable their own agent in a project they don’t lead', async () => {
    aServer({ '/agents/32/projects': [] })

    await show(AgentAccess, samsScribe(), sam, [checkoutApp])

    expect(card('checkout-app')!.querySelector('[data-testid=enable-in-project]')).toBeNull()
  })

  test('Enable in a project enables it there, taking work from anyone in the project', async () => {
    const requests = aServer({ '/agents/31/projects': [] })
    await show(AgentAccess, researcherTeamAgent(), alex, [project(2, 'docs-site', null, true)])

    card('docs-site')!.querySelector<HTMLButtonElement>('[data-testid=enable-in-project]')!.click()

    await vi.waitFor(() => expect(requests).toContainEqual({ method: 'PUT', path: '/projects/2/agents/31' }))
  })

  test("a team agent's models go through CoWork's gateway", async () => {
    aServer({ '/agents/31/projects': [] })

    await show(AgentAccess, researcherTeamAgent(), alex, [])

    expect(text(document.querySelector('[data-perm=models] .v'))).toBe("claude-haiku-4.5Through CoWork's gateway. No key in its sandbox.")
  })

  test("a personal agent's models are its harness's own sign-in on its machine", async () => {
    aServer({ '/agents/32/projects': [] })

    await show(AgentAccess, samsScribe(), sam, [])

    expect(text(document.querySelector('[data-perm=models] .v'))).toBe("Its harness's own sign-in on sam-desktopCoWork doesn't see or count it.")
  })

  test('taking work only from its owner in every project says so everywhere', async () => {
    aServer({ '/agents/32/projects': [{ ...enabledInCheckoutApp[0], takesWorkFrom: 'owner' }] })

    await show(AgentAccess, samsScribe(), sam, [checkoutApp])

    expect(text(document.querySelector('[data-perm=takesWorkFrom] .v'))).toBe('Only Sam')
  })
})

describe("An agent's page › Where it runs", () => {
  test('a team agent has no Disconnect: a pool starts a sandbox for each of its threads', async () => {
    aServer({ '/where': { pools: [] } })

    await show(AgentWhere, researcherTeamAgent(), alex, [])

    expect(document.querySelector('[data-testid=disconnect-agent]')).toBeNull()
  })

  test('a personal agent whose runner connected has Disconnect for its owner', async () => {
    aServer({})

    await show(AgentWhere, samsScribe(), sam, [])

    expect(document.querySelector('[data-testid=disconnect-agent]')).not.toBeNull()
  })

  test('a personal agent has no Disconnect for someone who isn’t its owner or an admin', async () => {
    aServer({})

    await show(AgentWhere, anAgent('reviewer', { placement: 'runner', connected: true, runnerHost: 'alex-laptop' }), sam, [])

    expect(document.querySelector('[data-testid=disconnect-agent]')).toBeNull()
  })
})
