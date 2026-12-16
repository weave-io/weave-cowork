import { describe, expect, it } from 'vitest'
import type { AccessItem, ThreadAgent } from '../../types'
import { accessAskAnswered, accessAskWhy, accessItems, accessLine, lookupsOf } from './access'

const item = (over: Partial<AccessItem>): AccessItem => ({
  resource: 'lumen-labs/checkout-app', level: 'write', state: 'granted', because: 'asked', scope: 'task', why: null,
  by: 'Rosa', at: null, waitingFor: null, through: "Lumen Labs' GitHub", ...over,
})
const builder = (access: AccessItem[]) => ({ handle: 'builder', access }) as unknown as ThreadAgent

describe('accessLine', () => {
  it('says the project’s standing access is the project’s, through its connection', () => {
    expect(accessLine(item({ state: 'standing', because: 'standing', by: null }))).toBe("write · the project's standing access · as CoWork, through Lumen Labs' GitHub")
  })
  it('says access someone allowed for the task lasts until the task ends, and who allowed it', () => {
    expect(accessLine(item({}))).toBe("write, until this task ends · allowed by Rosa · as CoWork, through Lumen Labs' GitHub")
  })
  it('says access a lead allowed for the project is the project’s', () => {
    expect(accessLine(item({ scope: 'project', by: 'Alex' }))).toBe("write · allowed by Alex for the project · as CoWork, through Lumen Labs' GitHub")
  })
  it('says whom an ask is waiting for', () => {
    expect(accessLine(item({ state: 'asking', waitingFor: 'Rosa' }))).toBe('write · asked, waiting for Rosa')
  })
  it('says who denied it', () => {
    expect(accessLine(item({ state: 'refused', because: 'denied' }))).toBe('write · Rosa denied it')
  })
  it('says access ended with the resolved thread', () => {
    expect(accessLine(item({ state: 'ended', endedBecause: 'resolved' }))).toBe('ended when the thread was resolved')
  })
})

describe('accessItems', () => {
  it('lists what counts first: granted, then standing, then waiting', () => {
    const items = accessItems([builder([item({ state: 'asking', resource: 'a/waiting' }), item({ state: 'standing', resource: 'a/standing' }), item({ resource: 'a/granted' })])])
    expect(items.map(i => i.resource)).toEqual(['a/granted', 'a/standing', 'a/waiting'])
  })
})

describe('the access ask card', () => {
  it('says why, the level and for how long, and through which connection', () => {
    expect(accessAskWhy({ why: 'The fix for LUM-142 is in this repository.', details: { level: 'write', through: "Lumen Labs' GitHub" } }))
      .toBe("“The fix for LUM-142 is in this repository.” · write, until this task ends · as CoWork, through Lumen Labs' GitHub")
  })
  it("says what a tool's ask would write to, and through which connection", () => {
    expect(accessAskWhy({ why: "Fixed on cowork/482.", details: { level: 'write', what: 'the Checkout team', through: "Lumen Labs' Linear" } }))
      .toBe("“Fixed on cowork/482.” · write to the Checkout team, until this task ends · as CoWork, through Lumen Labs' Linear")
  })
  it('says a connection service carries it out, and that its tool always asks', () => {
    expect(accessAskWhy({ why: 'Refund rounding, LUM-142', details: { level: 'write', what: 'the EU book', through: "Lumen Labs' Ledger", service: 'ledger-service', alwaysAsks: true } }))
      .toBe("“Refund rounding, LUM-142” · write to the EU book, until this task ends · its package says this always asks, even where agents may write · carried out by ledger-service, through Lumen Labs' Ledger")
  })
  it("says a read of a tool's resource as reading it, not reading to it", () => {
    expect(accessAskWhy({ why: '', details: { level: 'read', what: 'what names no team in Linear', through: "Lumen Labs' Linear" } }))
      .toBe("read what names no team in Linear, until this task ends · as CoWork, through Lumen Labs' Linear")
  })
  it('says a denied ask was told to the agent', () => {
    expect(accessAskAnswered({ status: 'denied' }, 'Rosa', 'builder')).toBe('Rosa denied it · builder was told')
  })
  it('says an ask allowed for the project was', () => {
    expect(accessAskAnswered({ status: 'answered', answer: 'project' }, 'Alex', 'builder')).toBe('Alex allowed it for the project')
  })
})

describe("an outside tool call's row", () => {
  it('says what CoWork looked up first, and what it said', () => {
    expect(lookupsOf({ lookups: [{ tool: 'get_file_metadata', said: 'the Checkout shared drive' }] })).toEqual([{ tool: 'get_file_metadata', said: 'the Checkout shared drive' }])
  })
  it('says nothing for a call that looked nothing up', () => {
    expect(lookupsOf({ outside: true, via: 'as CoWork · asked by Rosa' })).toEqual([])
  })
})
