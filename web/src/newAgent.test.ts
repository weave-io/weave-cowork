import { describe, expect, it } from 'vitest'
import { blankDraft, librarianDraft, missing, projectReach, stepsFor, summary, typedSomething, type Draft, type Facts, type ProjectAnswer, type ProjectReach } from './newAgent'
import type { HarnessProfile, ModelProvider } from './modelProviders'

// New agent, guided. Invented data: Lumen Labs, Alex (admin), Rosa (leads checkout-app), pool-01, the provider Lumen Anthropic.
const opencode: HarnessProfile = { id: 'opencode-2.4.1', label: 'OpenCode 2.4.1', image: 'cowork-sandbox-opencode:2.4.1', apis: ['anthropic-messages', 'openai-chat'], ownImage: false }
const claudeCode: HarnessProfile = { id: 'claude-code', label: 'Claude Code 2.1.341', image: 'cowork-sandbox-claude-code:2.1.341', apis: ['anthropic-messages'], ownImage: false }
const ownImage: HarnessProfile = { id: 'own-image', label: 'Your own image', image: '', apis: ['anthropic-messages', 'openai-chat'], ownImage: true }
const aProvider = (name: string, apis: ModelProvider['apis']): ModelProvider => ({ id: 7, kind: 'anthropic', kindLabel: 'Anthropic', name, baseUrl: '', apis, hasKey: true,
  keyUnreadable: false, keyEnding: '4f2c', checkedAt: null, works: true, checkError: null, models: ['claude-sonnet-4.5'], usedBy: 0, copilotSignedIn: null, fromBefore: false })
const lumenAnthropic = aProvider('Lumen Anthropic', ['anthropic-messages'])
const openRouter = aProvider('OpenRouter', ['openai-chat'])
const checkoutApp: ProjectReach = { id: 3, name: 'checkout-app', leads: ['Rosa'], people: 4, channels: ['#checkout-app'],
  repositories: [{ name: 'lumen/checkout-app', detail: '' }], tools: [{ name: 'Linear · LUM team', detail: '' }], network: ['pypi.org'], budget: '$62.00 of $200.00 this month' }

const draftOf = (more: Partial<Draft>): Draft => ({ ...blankDraft(), ...more })
const aFreshServer = (more: Partial<Facts> = {}): Facts => ({ you: 'Alex', takenHandles: ['alex'], onlinePools: [], providers: 0, profile: opencode, provider: null, projects: [], ...more })
const allSetUp = (more: Partial<Facts> = {}): Facts => aFreshServer({ onlinePools: ['pool-01'], providers: 1, provider: lumenAnthropic, projects: [checkoutApp], ...more })
const reviewer = (more: Partial<Draft> = {}) => draftOf({ kind: 'team', handle: 'reviewer', providerId: 7, model: 'claude-sonnet-4.5', projects: [3], ...more })
const scribe = (more: Partial<Draft> = {}) => draftOf({ kind: 'personal', handle: 'scribe', agentFolder: '/home/alex/notes', ...more })

describe('New agent’s steps', () => {
  it('has a Models step for a team agent', () => {
    expect(stepsFor('team')).toEqual(['Kind', 'Who it is', 'Where it runs', 'Models', 'What it may do', 'Review'])
  })

  it('has no Models step for a personal agent: its harness brings its own sign-in', () => {
    expect(stepsFor('personal')).toEqual(['Kind', 'Who it is', 'Where it runs', 'What it may do', 'Review'])
  })
})

describe('what a team agent still needs', () => {
  it('on a fresh server: a pool, a model provider and a project', () => {
    expect(missing(reviewer({ providerId: null, model: '', projects: [] }), aFreshServer())).toEqual({
      'Where it runs': 'No pool online yet', 'Models': 'No model provider yet', 'What it may do': 'Enable it in a project' })
  })

  it('nothing, once a pool is online, a provider and model are picked and it is enabled in a project', () => {
    expect(missing(reviewer(), allSetUp())).toEqual({})
  })

  it('a provider its harness can use, when the one picked speaks only another API', () => {
    expect(missing(reviewer({ profileId: 'claude-code' }), allSetUp({ profile: claudeCode, provider: openRouter }))['Models']).toBe('Pick a model provider')
  })

  it('a harness command and an image, for your own image', () => {
    expect(missing(reviewer({ image: ' ' }), allSetUp({ profile: ownImage }))['Where it runs']).toBe('Add its harness command and sandbox image')
  })
})

describe('what a personal agent still needs', () => {
  it('nothing beyond its agent folder: it needs no pool, model provider or project', () => {
    expect(missing(scribe(), aFreshServer())).toEqual({})
  })

  it('its agent folder', () => {
    expect(missing(scribe({ agentFolder: '' }), aFreshServer())).toEqual({ 'Where it runs': 'Add its agent folder' })
  })
})

describe('its name', () => {
  it.each([
    ['', 'Give it a name'],
    ['r', 'Its name: 2–31 lowercase letters, numbers, - and _'],
    ['code reviewer', 'Its name: 2–31 lowercase letters, numbers, - and _'],
    ['alex', '@alex is taken'],
    ['new', '@new is the address of New agent in Settings'],
  ])('“%s” needs: %s', (handle, says) => {
    expect(missing(scribe({ handle }), aFreshServer())['Who it is']).toBe(says)
  })

  it('is read the way people mention it: “@Reviewer” is @reviewer', () => {
    expect(missing(scribe({ handle: '@Reviewer' }), aFreshServer())['Who it is']).toBeUndefined()
  })
})

describe('“How @reviewer will work”', () => {
  const value = (d: Draft, f: Facts, key: string) => summary(d, f).find(l => l.key === key)
  it('marks in amber what a team agent on a fresh server still needs', () => {
    const lines = summary(reviewer({ providerId: null, model: '', projects: [] }), aFreshServer())
    expect(lines.filter(l => l.state === 'miss').map(l => l.label)).toEqual(['Runs', 'Models', 'Takes work from'])
  })

  it('says where a team agent runs, its model and who answers its asks, from the project it’s enabled in', () => {
    const d = reviewer(), f = allSetUp()
    expect([value(d, f, 'runs')!.value, value(d, f, 'models')!.value, value(d, f, 'asks')!.value]).toEqual([
      'A fresh sandbox per thread, on pool-01',
      "claude-sonnet-4.5 from Lumen Anthropic, through CoWork's gateway. The sandbox never sees the key.",
      'Whoever started the thread; then Rosa (lead) after 30 min'])
  })

  it('lists the standing access and budget of the projects a team agent is enabled in', () => {
    const d = reviewer(), f = allSetUp()
    expect([value(d, f, 'standing')!.value, value(d, f, 'spends')!.value]).toEqual(['lumen/checkout-app, Linear · LUM team', 'checkout-app: $62.00 of $200.00 this month'])
  })

  it('says a personal agent’s asks always come to its owner, and that it takes work only from them by default', () => {
    const d = scribe(), f = aFreshServer()
    expect([value(d, f, 'asks')!.value, value(d, f, 'takesWorkFrom')!.value]).toEqual(['You, Alex, always', 'Only you'])
  })

  it('says a personal agent runs on the machine picked, in its agent folder', () => {
    expect(value(scribe({ machine: 'alex-laptop' }), aFreshServer(), 'runs')!.value).toBe('On alex-laptop, in /home/alex/notes')
  })

  it('is quiet about everything until a kind is picked', () => {
    expect(summary(blankDraft(), aFreshServer()).every(l => l.state === 'tbd')).toBe(true)
  })
})

describe('what a project gives its agents', () => {
  const answer = (more: Partial<ProjectAnswer['locked']['budget']> = {}): ProjectAnswer => ({
    id: 3, name: 'checkout-app',
    folders: [{ kind: 'repository', name: 'app', url: 'https://github.com/lumen/checkout-app.git', branch: 'main', path: null, host: null, resource: { id: 'lumen/checkout-app' } }],
    people: [{ id: 2, role: 'lead' }, { id: 1, role: 'member' }, { id: 3, role: 'member' }],
    channels: [{ name: 'checkout-app', kind: 'text' }, { name: 'checkout-standup', kind: 'voice' }],
    locked: { network: ['pypi.org'], budget: { monthTokens: null, monthUsd: 200, usedTokens: 1200, usedCost: 62, costReported: true, ...more } },
  })
  const names: Record<number, string> = { 1: 'Alex', 2: 'Rosa', 3: 'Sam' }
  const tools = { tools: [{ name: 'LUM', kindName: 'Linear', noun: 'team', writes: false, accountWide: false }] }

  it('names its leads, its text channels, its repositories and tools', () => {
    const p = projectReach(answer(), tools, id => names[id]!)
    expect([p.leads, p.people, p.channels, p.repositories.map(r => r.name), p.tools.map(t => t.name)]).toEqual([
      ['Rosa'], 3, ['#checkout-app'], ['lumen/checkout-app'], ['Linear · LUM team']])
  })

  it('says its budget in dollars when the provider reports cost', () => {
    expect(projectReach(answer(), tools, id => names[id]!).budget).toBe('$62.00 of $200.00 this month')
  })

  it('says its budget in tokens when the provider reports no cost', () => {
    expect(projectReach(answer({ costReported: false, monthTokens: 50000 }), tools, id => names[id]!).budget).toBe('1,200 tokens of 50,000 tokens this month')
  })
})

describe('a draft worth keeping', () => {
  it('is one with something typed in it', () => {
    expect([typedSomething(blankDraft()), typedSomething(draftOf({ kind: 'team' })), typedSomething(draftOf({ handle: 'rev' }))]).toEqual([false, false, true])
  })
})

describe('setting up the built-in librarian', () => {
  const cowork = { agentId: null, handle: 'librarian', displayName: 'Librarian', about: 'Keeps the project\'s library and answers from it', instructions: 'You are the librarian.' }
  const librarian = (more: Partial<Draft> = {}) => ({ ...librarianDraft(cowork), providerId: 7, model: 'claude-sonnet-4.5', ...more })

  it('starts a team agent at Who it is, with its handle, name and CoWork\'s instructions', () => {
    const d = librarianDraft(cowork)
    expect([d.kind, d.step, d.handle, d.displayName, d.instructions, d.builtIn]).toEqual(['team', 1, 'librarian', 'Librarian', 'You are the librarian.', 'librarian'])
  })

  it('needs no project: a lead turning a project\'s library on enables it there', () => {
    expect(missing(librarian(), allSetUp({ projects: [] }))).toEqual({})
  })

  it('asks for another name when @librarian is taken', () => {
    expect(missing(librarian(), allSetUp({ takenHandles: ['librarian'] }))['Who it is']).toBe('@librarian is taken: give the librarian another name')
  })

  it('says it takes work in the projects whose library is on', () => {
    expect(summary(librarian(), allSetUp({ projects: [] })).find(l => l.key === 'takesWorkFrom')).toMatchObject({ value: 'Anyone in a project whose lead turns its library on', state: '' })
  })
})
