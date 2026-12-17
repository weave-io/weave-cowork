import { describe, expect, it } from 'vitest'
import { checkSentence, checkedAgo, ownPlan, whyNot, worksWith, type HarnessProfile } from './modelProviders'

const profiles: HarnessProfile[] = [
  { id: 'opencode-2.4.1', label: 'OpenCode 2.4.1', image: 'cowork-sandbox-opencode:2.4.1', apis: ['openai-chat', 'anthropic-messages'], ownImage: false },
  { id: 'claude-code', label: 'Claude Code 2.1.341', image: 'cowork-sandbox-claude-code:2.1.341', apis: ['anthropic-messages'], ownImage: false },
  { id: 'own-image', label: 'Your own image', image: '', apis: ['openai-chat'], ownImage: true },
]
const [openCode, claudeCode] = profiles as [HarnessProfile, HarnessProfile]

describe('worksWith', () => {
  it('names both built-in harnesses for a provider that speaks Anthropic\'s API', () => {
    expect(worksWith({ apis: ['anthropic-messages'] }, profiles)).toEqual({ yes: ['Claude Code', 'OpenCode'], no: [] })
  })
  it('says why Claude Code can\'t use a provider that speaks only OpenAI\'s API', () => {
    expect(worksWith({ apis: ['openai-chat'] }, profiles).no).toEqual(["not Claude Code: speaks only OpenAI's chat API"])
  })
})

describe('whyNot', () => {
  it('greys a provider that speaks only OpenAI\'s API for Claude Code', () => { expect(whyNot(claudeCode, { apis: ['openai-chat'] })).toBe("only OpenAI's API") })
  it('lets OpenCode use any provider', () => { expect(whyNot(openCode, { apis: ['openai-chat'] })).toBeNull() })
})

describe('checkedAgo', () => {
  it('says minutes for a check a few minutes old', () => { expect(checkedAgo(1_000_000, 1_000_000 + 125_000)).toBe('checked 2 min ago') })
  it('says when there was no check', () => { expect(checkedAgo(null)).toBe('not checked yet') })
})

describe('checkSentence', () => {
  it('says what was sent, the API and the harnesses that can use it', () => {
    expect(checkSentence({ works: true, error: null, models: [], model: 'claude-haiku-4-5' }, ['anthropic-messages'], profiles))
      .toBe("Asked for its models and sent one short message to claude-haiku-4-5. It speaks Anthropic's messages API, so Claude Code and OpenCode can use it.")
  })
  it('says which built-in harness can\'t use a provider that speaks only OpenAI\'s API, and why', () => {
    expect(checkSentence({ works: true, error: null, models: [], model: 'claude-haiku-4.5' }, ['openai-chat'], profiles))
      .toBe("Asked for its models and sent one short message to claude-haiku-4.5. It speaks OpenAI's chat API, so OpenCode can use it. Claude Code can't (it speaks Anthropic's API).")
  })
})

describe('ownPlan', () => {
  it('names whose plan it is', () => { expect(ownPlan('alex-lumen')).toBe("alex-lumen's own plan") })
  it('says one person\'s before a check said whose', () => { expect(ownPlan(null)).toBe("One person's own plan") })
})
