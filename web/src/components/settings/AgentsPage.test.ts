// @vitest-environment jsdom
import { afterEach, describe, expect, test } from 'vitest'
import { createApp, nextTick, type App } from 'vue'
import AgentsPage from './AgentsPage.vue'
import { store } from '../../store'
import type { Member } from '../../types'

// Settings › Agents: what the agent's owner or an admin may do with each agent. Disconnect revokes a runner's token, so only a personal
// agent whose runner connected has it; a team agent has no runner of its own (a pool starts a sandbox for each of its threads).
let app: App | null = null
afterEach(() => { app?.unmount(); app = null; store.members = []; document.body.innerHTML = '' })

const alex: Member = { id: 1, kind: 'person', handle: 'alex', displayName: 'Alex', removed: false, role: 'admin', ownerId: null, about: null, online: true,
  harnessCommand: null, agentFolder: null, runnerHost: null, connected: false }
const anAgent = (handle: string, more: Partial<Member>): Member => ({ ...alex, id: handle.length + 10, kind: 'agent', handle, displayName: handle, role: null,
  ownerId: alex.id, online: false, harnessCommand: ['opencode', 'acp'], ...more })
// what the server sends for each kind (Models.cs, MemberDto): a team agent always counts as connected
const researcherTeamAgent = () => anAgent('researcher', { placement: 'pool', connected: true, image: 'cowork-sandbox-opencode:2.4.1', model: 'claude-haiku-4.5' })
const reviewerPersonalAgent = () => anAgent('reviewer', { placement: 'runner', connected: true, agentFolder: '/home/alex/checkout-app', runnerHost: 'alex-laptop' })

async function peopleAsAdminWith(agent: Member) {
  Object.assign(store, { meId: alex.id, isAdmin: true, members: [alex, agent] })
  const host = document.createElement('div'); document.body.append(host)
  app = createApp(AgentsPage); app.mount(host); await nextTick()
  return (handle: string) => [...document.body.querySelectorAll(`[data-agent=${handle}] button`)].map(b => b.textContent?.trim())
}

describe('Settings › Agents', () => {
  test('a team agent has no Disconnect', async () => {
    const buttonsOf = await peopleAsAdminWith(researcherTeamAgent())

    expect(buttonsOf('researcher')).toEqual(['Activity', 'Edit', 'Remove'])
  })

  test('a personal agent whose runner connected has Disconnect', async () => {
    const buttonsOf = await peopleAsAdminWith(reviewerPersonalAgent())

    expect(buttonsOf('reviewer')).toEqual(['Activity', 'Edit', 'Disconnect', 'Remove'])
  })
})
