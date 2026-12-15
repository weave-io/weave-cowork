import { describe, expect, it } from 'vitest'
import { agentSettingsPath, parseSettingsPath, settingsGroups, settingsRedirect, type WhoAndWhat } from './settings'

// Invented data: Lumen Labs, with the projects Checkout app (Alex leads it) and Docs site.
const checkout = { id: 3, name: 'Checkout app', role: 'lead' as const }
const docs = { id: 4, name: 'Docs site', role: 'member' as const }
const alex = (more: Partial<WhoAndWhat> = {}): WhoAndWhat => ({ isAdmin: true, projects: [checkout, docs], agents: 4, people: 3, poolOffline: false, updatesFailing: false, ...more })
const sam = (more: Partial<WhoAndWhat> = {}): WhoAndWhat => alex({ isAdmin: false, projects: [docs], ...more })
const labels = (w: WhoAndWhat) => settingsGroups(w).map(g => `${g.label}: ${g.items.map(i => i.label).join(', ')}`)

describe('the Settings list', () => {
  it('groups an admin’s sections as You, Agents, Projects, People, Outside services and Server', () => {
    expect(labels(alex())).toEqual([
      'You: Profile and appearance',
      'Agents: Agents, Where agents run, Models',
      'Projects: Checkout app, Docs site, New project',
      'People: People, Services',
      'Outside services: Connections, Canvas packages',
      'Server: General, Emoji, Updates, Audit',
    ])
  })

  it('shows someone who isn’t an admin only what they could open before: no pools, models, connections or server', () => {
    expect(labels(sam())).toEqual([
      'You: Profile and appearance',
      'Agents: Agents',
      'Projects: Docs site, New project',
      'People: People, Services',
    ])
  })

  it('says which projects you lead', () => {
    const projects = settingsGroups(alex()).find(g => g.label === 'Projects')!.items
    expect(projects.map(p => [p.label, p.note, p.path])).toEqual([
      ['Checkout app', 'lead', '/settings/projects/3'], ['Docs site', undefined, '/settings/projects/4'], ['New project', undefined, '/settings/new-project']])
  })

  it('counts the agents and the people', () => {
    const items = settingsGroups(alex()).flatMap(g => g.items)
    expect([items.find(i => i.id === 'agents')!.count, items.find(i => i.id === 'people')!.count]).toEqual([4, 3])
  })

  it('puts a dot on Where agents run while a pool is offline', () => {
    const where = settingsGroups(alex({ poolOffline: true })).flatMap(g => g.items).find(i => i.id === 'where-agents-run')!
    expect(where.dot).toBe('A pool is offline')
  })

  it('puts a dot on Updates while updates are failing', () => {
    const updates = settingsGroups(alex({ updatesFailing: true })).flatMap(g => g.items).find(i => i.id === 'updates')!
    expect(updates.dot).toBe('Updates are failing')
  })
})

describe('Settings addresses', () => {
  it.each([
    ['/settings/where-agents-run', { section: 'where-agents-run', projectId: null }],
    ['/settings/projects/3', { section: 'project', projectId: 3 }],
    ['/settings/agents/reviewer', { section: 'agent', projectId: null, agentHandle: 'reviewer' }],
    ['/settings/agents/new', { section: 'new-agent', projectId: null }],
    ['/settings', { section: null, projectId: null }],
    ['/settings/', { section: null, projectId: null }],
    ['/settings/nothing-here', { section: null, projectId: null }],
  ])('reads %s', (path, place) => {
    expect(parseSettingsPath(path)).toEqual(place)
  })

  // an agent's page is /settings/agents/<handle>, and New agent is /settings/agents/new: an agent made as @new before the server refused that
  // name keeps it (stored names stay), so its page needs an address of its own
  it.each(['reviewer', 'new'])('takes @%s’s page address back to its page', handle => {
    expect(parseSettingsPath(agentSettingsPath(handle))).toEqual({ section: 'agent', projectId: null, agentHandle: handle })
  })

  it('reads an agent’s page by its handle with an @ in front', () => {
    expect(parseSettingsPath('/settings/agents/@new')).toEqual({ section: 'agent', projectId: null, agentHandle: 'new' })
  })

  it('says a channel’s address isn’t Settings', () => {
    expect(parseSettingsPath('/c/1')).toBeNull()
  })

  it('sends a project’s old address to its settings under Projects', () => {
    expect(settingsRedirect('/p/3', {})).toEqual({ path: '/settings/projects/3' })
  })

  it('lands the return from connecting a service on Connections, with what it said', () => {
    expect(settingsRedirect('/', { connected: 'GitHub' })).toEqual({ path: '/settings/connections', query: { connected: 'GitHub' } })
  })

  it('lands a failed connect on Connections, with why', () => {
    expect(settingsRedirect('/', { 'connection-error': 'GitHub said 401' })).toEqual({ path: '/settings/connections', query: { 'connection-error': 'GitHub said 401' } })
  })

  it('leaves a channel’s address alone', () => {
    expect(settingsRedirect('/c/1', { post: '4' })).toBeNull()
  })
})
