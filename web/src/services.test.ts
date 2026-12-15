import { describe, expect, it } from 'vitest'
import { fromLine, shortRef } from './services'

describe("a service's post says which job it came from", () => {
  it('names the workflow and the branch', () => {
    expect(fromLine({ workflow: 'deploy.yml', ref: 'refs/heads/main', run: '8813' })).toBe('from deploy.yml on main')
  })
  it('names only the workflow when the token had no ref', () => {
    expect(fromLine({ workflow: 'deploy.yml' })).toBe('from deploy.yml')
  })
  it('names only the branch when the token had no workflow', () => {
    expect(fromLine({ ref: 'refs/heads/main' })).toBe('on main')
  })
  it('says nothing when the token said neither', () => {
    expect(fromLine({ run: '8813' })).toBeNull()
  })
})

describe('a git ref as people say it', () => {
  it('drops refs/tags/ from a tag', () => {
    expect(shortRef('refs/tags/v2.1')).toBe('v2.1')
  })
  it("keeps a pull request's ref as it is", () => {
    expect(shortRef('refs/pull/88/merge')).toBe('refs/pull/88/merge')
  })
})
