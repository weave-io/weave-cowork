// @vitest-environment jsdom
import { afterEach, describe, expect, test, vi } from 'vitest'
import { createApp, nextTick, type App } from 'vue'
import { createRouter, createMemoryHistory } from 'vue-router'
import NewAgent from './NewAgent.vue'
import { store } from '../../store'
import { draft, discardDraft } from '../../newAgent'
import type { Channel, Member, Project } from '../../types'

// Settings › Agents › New agent: it sends the commands that exist (add the agent, enable it in each project), offers only what the server accepts
// (a project's lead, or an admin, enables an agent they own), and keeps a draft with something typed in it from Escape. Invented data: Lumen Labs,
// Alex (admin), Rosa (leads checkout-app), Sam (a contributor who leads docs-site), pool-01, the provider Lumen Anthropic.
let app: App | null = null
afterEach(() => { app?.unmount(); app = null; discardDraft(); Object.assign(store, { members: [], projects: [], channels: [] }); document.body.innerHTML = ''; vi.unstubAllGlobals() })

const person = (id: number, handle: string, role: Member['role']): Member => ({ id, kind: 'person', handle, displayName: handle[0]!.toUpperCase() + handle.slice(1), removed: false,
  role, ownerId: null, about: null, online: true, harnessCommand: null, agentFolder: null, runnerHost: null, connected: false })
const alex = person(1, 'alex', 'admin'), rosa = person(2, 'rosa', 'member'), sam = person(3, 'sam', 'member')
const reviewer: Member = { ...alex, id: 40, kind: 'agent', handle: 'reviewer', displayName: 'reviewer', role: null, ownerId: alex.id, placement: 'pool', connected: true }
const project = (id: number, name: string, canEdit: boolean): Project => ({ id, name, about: '', role: canEdit ? 'lead' : 'member', canEdit })
const checkoutApp = project(3, 'checkout-app', true)
const checkoutChannel: Channel = { id: 9, name: 'checkout-app', kind: 'text', topic: '', isPrivate: false, creatorId: rosa.id, memberIds: [alex.id, rosa.id], canManage: true, projectId: 3 }
const projectAnswer = (id: number, name: string, lead: number) => ({ id, name, folders: [], people: [{ id: lead, role: 'lead' }], channels: [{ name, kind: 'text' }],
  locked: { network: [], budget: { monthTokens: null, monthUsd: null, usedTokens: 0, usedCost: null, costReported: false } } })

/** The server, as fetch sees it: answers by method and path, and every request with its body is kept. */
function aServer(answers: Record<string, unknown>) {
  const requests: { method: string; path: string; body: any }[] = []
  vi.stubGlobal('fetch', vi.fn(async (url: string, init?: RequestInit) => {
    const path = url.replace(/^\/api/, ''), method = init?.method ?? 'GET'
    requests.push({ method, path, body: init?.body ? JSON.parse(init.body as string) : null })
    return new Response(JSON.stringify(answers[`${method} ${path}`] ?? answers[path] ?? { ok: true }), { status: 200 })
  }))
  return requests
}
const aServerWithAPoolAndAProvider = (more: Record<string, unknown> = {}) => aServer({
  '/agents/harness-profiles': [{ id: 'opencode-2.4.1', label: 'OpenCode 2.4.1', image: 'cowork-sandbox-opencode:2.4.1', apis: ['anthropic-messages', 'openai-chat'], ownImage: false }],
  '/settings/models/providers': { kinds: [], providers: [{ id: 7, kind: 'anthropic', kindLabel: 'Anthropic', name: 'Lumen Anthropic', baseUrl: '', apis: ['anthropic-messages'], hasKey: true,
    keyUnreadable: false, keyEnding: '4f2c', checkedAt: null, works: true, checkError: null, models: ['claude-sonnet-4.5'], usedBy: 0, copilotSignedIn: null, fromBefore: false }] },
  '/where': { runners: [], pools: [{ id: 1, name: 'pool-01', online: true, enrolled: true, slots: 2, busy: 0 }] },
  '/projects/3': projectAnswer(3, 'checkout-app', rosa.id), '/projects/4': projectAnswer(4, 'docs-site', sam.id),
  ...more,
})
async function newAgentAs(as: Member, projects: Project[]) {
  Object.assign(store, { meId: as.id, isAdmin: as.role === 'admin', members: [alex, rosa, sam], projects, channels: [checkoutChannel] })
  const router = createRouter({ history: createMemoryHistory(), routes: [{ path: '/:p(.*)*', component: { template: '<div />' } }] })
  await router.push('/settings/agents/new')
  const host = document.createElement('div'); document.body.append(host)
  app = createApp(NewAgent).use(router); app.mount(host)
  await settle()
}
const settle = async () => { for (let i = 0; i < 6; i++) { await new Promise(r => setTimeout(r)); await nextTick() } }
const $ = <T extends Element = HTMLElement>(s: string) => document.querySelector<T>(s)

describe('New agent', () => {
  test('makes a team agent, then enables it in the projects picked, and says it is ready with a link to the project’s channel', async () => {
    const requests = aServerWithAPoolAndAProvider({ 'POST /agents': { agentId: 40, handle: 'reviewer', teamAgent: true },
      '/bootstrap': { server: { name: 'Lumen Labs' }, meId: 1, isAdmin: true, members: [alex, rosa, sam, reviewer], channels: [checkoutChannel], projects: [checkoutApp] } })
    await newAgentAs(alex, [checkoutApp])
    Object.assign(draft, { kind: 'team', handle: 'reviewer', projects: [3], step: 5 }); await settle()

    $<HTMLButtonElement>('[data-testid=create-agent]')!.click(); await settle()

    expect(requests.filter(r => r.method !== 'GET').map(r => [r.method, r.path, r.body])).toEqual([
      ['POST', '/agents', { handle: 'reviewer', about: '', instructions: '', placement: 'pool', harnessProfile: 'opencode-2.4.1', modelProviderId: 7, model: 'claude-sonnet-4.5' }],
      ['PUT', '/projects/3/agents/40', { takesWorkFrom: 'members' }]])
    expect([$('[data-testid=agent-ready]')?.textContent?.includes('@reviewer is ready'), $('[data-testid=ready-go-channel]')?.textContent?.trim()]).toEqual([true, 'Go to #checkout-app'])
  })

  test('offers a switch only in projects where the server lets you enable your agent, and names the lead elsewhere', async () => {
    aServerWithAPoolAndAProvider()
    await newAgentAs(sam, [project(3, 'checkout-app', false), project(4, 'docs-site', true)])
    Object.assign(draft, { kind: 'personal', handle: 'scribe', agentFolder: '/home/sam/notes', step: 3 }); await settle()

    expect([!!$('[data-project=docs-site] [role=switch]'), !!$('[data-project=checkout-app] [role=switch]'), $('[data-project=checkout-app] [data-testid=lead-adds-agents]')?.textContent])
      .toEqual([true, false, 'Rosa adds agents here'])
  })

  test('says only an admin makes a team agent to someone who isn’t one', async () => {
    aServerWithAPoolAndAProvider()
    await newAgentAs(sam, [])

    $<HTMLButtonElement>('[data-kind=team]')!.click(); await nextTick()

    expect([draft.kind, $('[data-kind=team] .who')?.textContent]).toEqual([null, 'Only an admin makes one. Ask Alex.'])
  })

  test('keeps a draft with something typed in it when Escape is pressed', async () => {
    aServerWithAPoolAndAProvider()
    await newAgentAs(alex, [checkoutApp])
    Object.assign(draft, { kind: 'personal', handle: 'scrib', step: 1 }); await nextTick()

    const escape = new KeyboardEvent('keydown', { key: 'Escape', bubbles: true, cancelable: true })
    document.body.dispatchEvent(escape)

    expect(escape.defaultPrevented).toBe(true)
  })

  test('lets Escape leave while nothing has been typed', async () => {
    aServerWithAPoolAndAProvider()
    await newAgentAs(alex, [checkoutApp])

    const escape = new KeyboardEvent('keydown', { key: 'Escape', bubbles: true, cancelable: true })
    document.body.dispatchEvent(escape)

    expect(escape.defaultPrevented).toBe(false)
  })
})
