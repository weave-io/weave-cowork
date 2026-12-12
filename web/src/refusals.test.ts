import { describe, expect, it } from 'vitest'
import { fix, headline, why, type FixRequest } from './refusals'

const aRequest = (reason: FixRequest['reason']): FixRequest => ({
  id: 41, reason, agentId: 7, askerId: 3, postId: 12, threadId: null, channelId: 5, channelName: 'checkout-app',
  projectId: 2, projectName: 'Checkout app', excerpt: '@researcher compare the rounding', at: 0,
})

describe('a request to let an owner-only agent take work', () => {
  it('runs the grant change the project settings run, widening it to the members', () => {
    expect(fix(aRequest('owner'), 'Rosa', 'researcher')).toMatchObject({ method: 'PUT', path: '/projects/2/agents/7', body: { takesWorkFrom: 'members' } })
  })
  it('says on its button who will be able to give it work', () => {
    expect(fix(aRequest('owner'), 'Rosa', 'researcher').label).toBe('Let anyone in Checkout app give it work')
  })
  it('tells the owner the agent only takes work from them', () => {
    expect(why(aRequest('owner'), 'Rosa', 'researcher')).toBe('In Checkout app, researcher only takes work from you.')
  })
  it('says who asked which agent', () => {
    expect(headline(aRequest('owner'), 'Rosa', 'researcher')).toBe("Rosa asked researcher for something, and it didn't take it.")
  })
})

describe('a request to add whoever asked to the project', () => {
  it('adds them as a contributor, as the project settings do', () => {
    expect(fix(aRequest('members'), 'Rosa', 'researcher')).toMatchObject({ path: '/projects/2/members/3', body: { role: 'member' } })
  })
})

describe('a request to add the agent to the project', () => {
  it('adds it taking work from the project\'s members', () => {
    expect(fix(aRequest('project'), 'Rosa', 'researcher')).toMatchObject({ path: '/projects/2/agents/7', body: { takesWorkFrom: 'members' } })
  })
  it('says the agent never saw the mention', () => {
    expect(headline(aRequest('project'), 'Rosa', 'researcher')).toBe("Rosa mentioned researcher, but it didn't see it.")
  })
})

describe('a request to add the agent to the channel', () => {
  it('adds it to the channel it was mentioned in', () => {
    expect(fix(aRequest('channel'), 'Rosa', 'researcher')).toMatchObject({ path: '/channels/5/members/7' })
  })
  it('names the channel on its button', () => {
    expect(fix(aRequest('channel'), 'Rosa', 'researcher').label).toBe('Add researcher to #checkout-app')
  })
})
