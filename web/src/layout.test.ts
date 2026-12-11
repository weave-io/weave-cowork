// @vitest-environment jsdom
import { describe, expect, test } from 'vitest'
import { membersHidden, toggleMembers } from './layout'

// The header's panel button hides the member list beside the page, and the browser remembers it.
describe('toggleMembers', () => {
  test('hiding the member list is remembered in the browser', () => {
    membersHidden.value = false

    toggleMembers()

    expect([membersHidden.value, localStorage.getItem('weave:members-hidden')]).toEqual([true, '1'])
  })
  test('showing it again is remembered too', () => {
    membersHidden.value = true

    toggleMembers()

    expect([membersHidden.value, localStorage.getItem('weave:members-hidden')]).toEqual([false, '0'])
  })
})
