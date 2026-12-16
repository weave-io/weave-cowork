import { describe, expect, it } from 'vitest'
import { agentSettingsPath, parseSettingsPath, railDot, settingsGroups, settingsHome, settingsRedirect, type WhoAndWhat } from './settings'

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
      'Agents: Agents, Where agents run, Models, Memory',
      'Projects: Checkout app, Docs site, New project',
      'People: People, Services',
      'Outside services: Connections, Canvas packages',
      'Server: General, Emoji, Updates, Audit',
    ])
  })

  it('shows someone who isn’t an admin only what they can use: their own machines, no pools, models, services, connections or server', () => {
    expect(labels(sam())).toEqual([
      'You: Profile and appearance',
      'Agents: Agents, Your machines, Memory',
      'Projects: Docs site, New project',
      'People: People',
    ])
  })

  it('puts Get started first for an admin until all five are done, with how many are', () => {
    const first = settingsGroups(alex({ started: 1 }))[0]!
    expect(first.items.map(i => [i.label, i.progress, i.path])).toEqual([['Get started', '1 of 5', '/settings/get-started']])
  })

  it('leaves Get started out once all five are done', () => {
    expect(labels(alex({ started: 5 }))[0]).toBe('You: Profile and appearance')
  })

  it('leaves Get started out while how far along it is isn’t known yet', () => {
    expect(labels(alex({ started: null }))[0]).toBe('You: Profile and appearance')
  })

  it('never shows Get started to someone who isn’t an admin', () => {
    expect(labels(sam({ started: 1 }))[0]).toBe('You: Profile and appearance')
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
    ['/settings/get-started', { section: 'get-started', projectId: null }],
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

describe('where Settings opens on a computer', () => {
  it('opens on Get started for an admin while it isn’t done', () => {
    expect(settingsHome(true, 1)).toBe('/settings/get-started')
  })

  it('opens on Agents for an admin once Get started is done', () => {
    expect(settingsHome(true, 5)).toBe('/settings/agents')
  })

  it('waits while an admin’s Get started isn’t known yet', () => {
    expect(settingsHome(true, null)).toBeNull()
  })

  it('opens on Agents for someone who isn’t an admin', () => {
    expect(settingsHome(false, null)).toBe('/settings/agents')
  })
})

describe('the dot on the rail’s Settings gear', () => {
  it('is the accent for an admin while Get started isn’t done, saying how far it is', () => {
    expect(railDot(alex({ started: 2 }))).toEqual({ tone: 'get-started', label: 'Get started: 2 of 5 done' })
  })

  it('goes once Get started is done', () => {
    expect(railDot(alex({ started: 5 }))).toBeNull()
  })

  it('waits while an admin’s Get started isn’t known yet', () => {
    expect(railDot(alex({ started: null }))).toBeNull()
  })

  it('isn’t there for someone who isn’t an admin', () => {
    expect(railDot(sam({ started: 1, poolOffline: true }))).toBeNull()
  })

  it('is amber when a pool is offline, and says Get started too', () => {
    expect(railDot(alex({ started: 2, poolOffline: true }))).toEqual({ tone: 'attention', label: 'A pool is offline; Get started: 2 of 5 done' })
  })

  it('is amber when updates are failing once Get started is done', () => {
    expect(railDot(alex({ started: 5, updatesFailing: true }))).toEqual({ tone: 'attention', label: 'Updates are failing' })
  })
})
