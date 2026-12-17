// @vitest-environment jsdom
import { afterEach, describe, expect, test, vi } from 'vitest'
import { createApp, h, nextTick, type App, type Component } from 'vue'
import { createRouter, createMemoryHistory } from 'vue-router'
import InlineProvider from './new-agent/InlineProvider.vue'
import ModelProviderDialog from '../modals/ModelProviderDialog.vue'
import ModelProviderList from './ModelProviderList.vue'
import PeoplePage from './PeoplePage.vue'
import { store } from '../../store'
import type { Member } from '../../types'
import type { HarnessProfile, ModelProvider, ProviderKind } from '../../modelProviders'

// Your Copilot plan, on this machine (decided 17 December 2026, 1A 2A) in the screens that add and list model providers: both add screens offer
// it with no key and say whose plan it is before adding it, or how to sign the server's machine in; Settings › Models checks it like any provider
// and says whose plan it is; People says whose plan the team agents spend. Invented data: Lumen Labs, Alex (admin, GitHub login alex-lumen), Rosa.
let app: App | null = null
afterEach(() => { app?.unmount(); app = null; Object.assign(store, { members: [], meId: 0, isAdmin: false, modal: null }); document.body.innerHTML = ''; vi.unstubAllGlobals() })

const person = (id: number, handle: string, displayName: string, role: Member['role']): Member => ({ id, kind: 'person', handle, displayName, removed: false,
  role, ownerId: null, about: null, online: true, harnessCommand: null, agentFolder: null, runnerHost: null, connected: false })
const alex = person(1, 'alex', 'Alex Morgan', 'admin'), rosa = person(2, 'rosa', 'Rosa Delgado', 'member')
const kinds: ProviderKind[] = [
  { id: 'anthropic', label: 'Anthropic', apis: ['anthropic-messages'], needsAddress: false, needsKey: true, keyRequired: true },
  { id: 'github-copilot', label: 'Your Copilot plan, on this machine', apis: ['openai-chat'], needsAddress: false, needsKey: false, keyRequired: false },
]
const profiles: HarnessProfile[] = [
  { id: 'opencode-2.4.1', label: 'OpenCode 2.4.1', image: 'cowork-sandbox-opencode:2.4.1', apis: ['openai-chat', 'anthropic-messages'], ownImage: false },
  { id: 'claude-code', label: 'Claude Code 2.1.341', image: 'cowork-sandbox-claude-code:2.1.341', apis: ['anthropic-messages'], ownImage: false },
]
const alexsCopilot = (more: Partial<ModelProvider> = {}): ModelProvider => ({ id: 3, kind: 'github-copilot', kindLabel: 'Your Copilot plan, on this machine', name: "Alex's Copilot",
  baseUrl: '', apis: ['openai-chat'], hasKey: false, keyUnreadable: false, keyEnding: null, checkedAt: Date.now() - 60_000, works: true, checkError: null,
  models: ['claude-haiku-4.5', 'gpt-5-mini'], usedBy: 2, copilotSignedIn: true, fromBefore: false, account: 'alex-lumen', plan: 'Copilot Business', ...more })
const signedIn = { signedIn: true, login: 'alex-lumen', plan: 'Copilot Business' }, notSignedIn = { signedIn: false, login: null, plan: null }
const works = { check: { works: true, error: null, models: ['claude-haiku-4.5'], model: 'claude-haiku-4.5', account: 'alex-lumen', plan: 'Copilot Business' } }

/** Answers a path gives one after another, the last one from then on. */
const inTurn = (...answers: unknown[]) => ({ inTurn: answers })
/** The server, as fetch sees it: answers by method and path, and every request with its body is kept. */
function aServer(answers: Record<string, unknown>) {
  const requests: { method: string; path: string; body: any }[] = []
  vi.stubGlobal('fetch', vi.fn(async (url: string, init?: RequestInit) => {
    const path = url.replace(/^\/api/, ''), method = init?.method ?? 'GET'
    requests.push({ method, path, body: init?.body ? JSON.parse(init.body as string) : null })
    const answer = answers[`${method} ${path}`] ?? answers[path] ?? { ok: true }
    const turns = (answer as { inTurn?: unknown[] }).inTurn
    return new Response(JSON.stringify(turns ? (turns.length > 1 ? turns.shift() : turns[0]) : answer), { status: 200 })
  }))
  return requests
}
async function show(component: Component, props: Record<string, unknown> = {}, as: Member = alex) {
  Object.assign(store, { meId: as.id, isAdmin: as.role === 'admin', members: [alex, rosa], serverName: 'Lumen Labs' })
  const router = createRouter({ history: createMemoryHistory(), routes: [{ path: '/:p(.*)*', component: { template: '<div />' } }] })
  await router.push('/settings')
  const host = document.createElement('div'); document.body.append(host)
  app = createApp({ render: () => h(component, props) }).use(router); app.mount(host)
  await settle()
}
const settle = async () => { for (let i = 0; i < 6; i++) { await new Promise(r => setTimeout(r)); await nextTick() } }
const $ = <T extends Element = HTMLElement>(s: string) => document.querySelector<T>(s)
const text = (s: string) => $(s)?.textContent?.replace(/\s+/g, ' ').trim() ?? ''
const type = async (name: string, value: string) => { const i = $<HTMLInputElement>(`[name=${name}]`)!; i.value = value; i.dispatchEvent(new Event('input')); await settle() }

describe('New agent › Models, adding a model provider', () => {
  test('offers your Copilot plan, on this machine', async () => {
    aServer({})
    await show(InlineProvider, { kinds, profiles })

    expect(text('[data-kind=github-copilot]')).toContain('Your Copilot plan, on this machine')
  })

  test('says whose plan it is once your Copilot plan is picked', async () => {
    aServer({ '/settings/models/kinds/github-copilot/sign-in': signedIn })
    await show(InlineProvider, { kinds, profiles })

    $('[data-kind=github-copilot]')!.click(); await settle()

    expect(text('[data-testid=machine-signed-in]')).toContain('signed in to GitHub Copilot as alex-lumen (Copilot Business)')
    expect(text('[data-testid=whose-plan]')).toContain("This is alex-lumen's own plan")
  })

  test('asks for no key for your Copilot plan', async () => {
    aServer({ '/settings/models/kinds/github-copilot/sign-in': signedIn })
    await show(InlineProvider, { kinds, profiles })

    $('[data-kind=github-copilot]')!.click(); await settle()

    expect($('[name=providerKey]')).toBeNull()
  })

  test('checks, then adds your Copilot plan under its stored kind, with no key', async () => {
    const requests = aServer({ '/settings/models/kinds/github-copilot/sign-in': signedIn, 'POST /settings/models/providers/check': works,
      'POST /settings/models/providers': { provider: alexsCopilot(), check: works.check } })
    await show(InlineProvider, { kinds, profiles })
    $('[data-kind=github-copilot]')!.click(); await settle()
    await type('providerName', "Alex's Copilot")

    $('[data-testid=check-and-add-provider]')!.click(); await settle()

    expect(requests.find(r => r.method === 'POST' && r.path === '/settings/models/providers')?.body).toEqual({ kind: 'github-copilot', name: "Alex's Copilot", baseUrl: '' })
  })

  test('says how to sign the server\'s machine in when it isn\'t', async () => {
    aServer({ '/settings/models/kinds/github-copilot/sign-in': notSignedIn })
    await show(InlineProvider, { kinds, profiles })

    $('[data-kind=github-copilot]')!.click(); await settle()

    expect(text('[data-testid=machine-not-signed-in]')).toContain('run opencode auth login and pick GitHub Copilot, then Check again')
  })

  test('Check again finds the sign-in once the server\'s machine is signed in', async () => {
    aServer({ '/settings/models/kinds/github-copilot/sign-in': inTurn(notSignedIn, signedIn) })
    await show(InlineProvider, { kinds, profiles })
    $('[data-kind=github-copilot]')!.click(); await settle()

    $('[data-testid=check-sign-in-again]')!.click(); await settle()

    expect($('[data-testid=machine-signed-in]')).not.toBeNull()
  })
})

describe('Settings › Models, Add a model provider', () => {
  test('says whose plan it is once your Copilot plan is picked, without the line that it comes with the GitHub App', async () => {
    aServer({ '/settings/models/providers': { providers: [], kinds }, '/agents/harness-profiles': profiles, '/settings/models/kinds/github-copilot/sign-in': signedIn })
    await show(ModelProviderDialog)

    document.querySelector<HTMLInputElement>('[data-kind=github-copilot] input')!.click(); await settle()

    expect(text('[data-testid=model-provider-dialog]')).toContain("This is alex-lumen's own plan")
    expect(text('[data-testid=model-provider-dialog]')).not.toContain('GitHub App.')
  })

  test('offers no Add while the server\'s machine isn\'t signed in', async () => {
    aServer({ '/settings/models/providers': { providers: [], kinds }, '/agents/harness-profiles': profiles, '/settings/models/kinds/github-copilot/sign-in': notSignedIn })
    await show(ModelProviderDialog)
    document.querySelector<HTMLInputElement>('[data-kind=github-copilot] input')!.click(); await settle()

    await type('providerName', "Alex's Copilot")

    expect($<HTMLButtonElement>('[data-testid=save-provider]')!.disabled).toBe(true)
  })
})

describe('Settings › Models, the list', () => {
  test('says your Copilot plan is alex-lumen\'s own plan', async () => {
    aServer({ '/settings/models/providers': { providers: [alexsCopilot()], kinds }, '/agents/harness-profiles': profiles })
    await show(ModelProviderList)

    expect(text('[data-testid=provider-own-plan]')).toBe("alex-lumen's own plan")
  })

  test('no longer says your Copilot plan works only while you\'re the only person here', async () => {
    aServer({ '/settings/models/providers': { providers: [alexsCopilot()], kinds }, '/agents/harness-profiles': profiles })
    await show(ModelProviderList)

    expect(text('[data-testid=model-provider]')).not.toContain('only person here')
  })

  test('checks your Copilot plan again like any provider', async () => {
    const requests = aServer({ '/settings/models/providers': { providers: [alexsCopilot()], kinds }, '/agents/harness-profiles': profiles })
    await show(ModelProviderList)

    $('[data-testid=check-provider]')!.click(); await settle()

    expect(requests.some(r => r.method === 'POST' && r.path === '/settings/models/providers/3/check')).toBe(true)
  })
})

describe('Settings › People', () => {
  test('tells an admin whose own Copilot plan the team agents use', async () => {
    aServer({ '/settings/models/providers': { providers: [alexsCopilot()], kinds } })
    await show(PeoplePage)

    expect(text('[data-testid=own-plan-banner]')).toContain("Team agents here use alex-lumen's own Copilot plan (Alex's Copilot)")
  })

  test('says nothing of a Copilot plan no team agent uses', async () => {
    aServer({ '/settings/models/providers': { providers: [alexsCopilot({ usedBy: 0 })], kinds } })
    await show(PeoplePage)

    expect($('[data-testid=own-plan-banner]')).toBeNull()
  })
})
