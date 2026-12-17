import { describe, expect, it } from 'vitest'
import { boardChip, boardChipsInto, boardCitesOf, boardOf, openQuestions, partLabel, selectionWords, STEP_SHOWN_MS, stepToShow, type BoardStep, type PartInfo } from './agents'

const RETRY_FLOW: Record<string, PartInfo> = {
  s1: { kind: 'section', label: 'Happy path' },
  n1: { kind: 'sticky', label: '3 emails for one decline' },
  n3: { kind: 'sticky', label: 'which retry failed' },
  b2: { kind: 'shape', label: 'Retry in 1 h' },
  a1: { kind: 'arrow', label: 'arrow' },
}

describe('selectionWords', () => {
  it('names a kind with one part selected by its words, and counts a kind with more', () => {
    expect(selectionWords(['n1', 'n3', 'b2'], RETRY_FLOW)).toBe('2 stickies and Retry in 1 h')
  })
  it('names a single part by its words', () => {
    expect(selectionWords(['s1'], RETRY_FLOW)).toBe('Happy path')
  })
  it('lists three kinds with commas and a last "and"', () => {
    expect(selectionWords(['n1', 'n3', 'b2', 's1'], RETRY_FLOW)).toBe('2 stickies, Retry in 1 h and Happy path')
  })
  it('says a part the page does not know yet by its id', () => {
    expect(selectionWords(['n9'], null)).toBe('n9')
  })
})

describe('partLabel', () => {
  it('says a part by its text on one line', () => {
    expect(partLabel('sticky', 'Support can\'t see\nwhich retry failed')).toBe('Support can\'t see which retry failed')
  })
  it('shortens long text to 48 characters', () => {
    expect(partLabel('sticky', 'x'.repeat(60))).toBe(`${'x'.repeat(47)}…`)
  })
  it('says what a part without text is', () => {
    expect(partLabel('stroke', '')).toBe('a drawing')
  })
})

describe('boardCitesOf', () => {
  it('marks each cite where it stands and lists the parts cited, each once, in order', () => {
    const r = boardCitesOf('Read together: [b2] runs whatever the decline was [n1], and [b2] again.')
    expect(r.ids).toEqual(['b2', 'n1'])
    expect(r.text).toBe('Read together: \uE002b2\uE003 runs whatever the decline was \uE002n1\uE003, and \uE002b2\uE003 again.')
  })
  it('leaves a markdown link\'s text alone', () => {
    expect(boardCitesOf('see [n1](https://example.com/n1)').ids).toEqual([])
  })
  it('leaves what is not a part id alone', () => {
    expect(boardCitesOf('[post 221] [x1] [n0] [note]').ids).toEqual([])
  })
})

describe('boardChipsInto and boardChip', () => {
  it('puts a chip with the part\'s words where each cite was, naming its board', () => {
    const html = boardChipsInto('<p>See \uE002b2\uE003.</p>', id => boardChip(id, 7, RETRY_FLOW[id]))
    expect(html).toContain('data-board-cite="b2" data-board="7"')
    expect(html).toContain('Retry in 1 h</button>.</p>')
  })
  it('escapes a part\'s words', () => {
    expect(boardChip('n1', 7, { kind: 'sticky', label: '<b>"x"</b>' })).toContain('&lt;b&gt;&quot;x&quot;&lt;/b&gt;')
  })
  it('says the id of a part the page does not know', () => {
    expect(boardChip('n9', null, undefined)).toMatch(/>n9<\/button>$/)
  })
})

describe('boardOf', () => {
  it('picks the newest of the thread\'s boards that has the part', () => {
    expect(boardOf('n1', [{ id: 3, parts: RETRY_FLOW }, { id: 5, parts: { b1: { kind: 'shape', label: 'x' } } }])).toBe(3)
  })
  it('falls back to the newest board when none has it yet', () => {
    expect(boardOf('n9', [{ id: 3, parts: RETRY_FLOW }, { id: 5, parts: null }])).toBe(5)
  })
  it('has no board in a thread without one', () => {
    expect(boardOf('n1', [])).toBeNull()
  })
})

describe('openQuestions', () => {
  const RESEARCHER = 9, SAM = 2
  const isAgent = (id: number) => id === RESEARCHER
  const said = (authorId: number, body: string, kind = 'text') => ({ authorId, body, kind })

  it('asks about the parts cited on a line of an agent\'s post that has a question mark', () => {
    const replies = [said(SAM, 'what can you infer?'), said(RESEARCHER, 'Read together: [b2] sends [n1].\n1. Is the 1 h wait our choice? [b2]\n2. Should the tries start again? [n4]')]
    expect(openQuestions(replies, isAgent)).toEqual([{ part: 'b2', agentId: RESEARCHER }, { part: 'n4', agentId: RESEARCHER }])
  })
  it('closes them once a person replies in the thread', () => {
    const replies = [said(RESEARCHER, 'Is the 1 h wait our choice? [b2]'), said(SAM, 'the bank advises it')]
    expect(openQuestions(replies, isAgent)).toEqual([])
  })
  it('keeps them open past what is not a person\'s reply (a canvas card, a tool line)', () => {
    const replies = [said(RESEARCHER, 'Is the 1 h wait our choice? [b2]'), said(SAM, 'Retry flow', 'canvas')]
    expect(openQuestions(replies, isAgent)).toEqual([{ part: 'b2', agentId: RESEARCHER }])
  })
  it('does not ask about parts cited on a line without a question mark', () => {
    expect(openQuestions([said(RESEARCHER, 'Grouped [n1] and [n3].')], isAgent)).toEqual([])
  })
})

describe('stepToShow', () => {
  const step = (over: Partial<BoardStep> = {}): BoardStep => ({ step: 'st-1', agentId: 9, summary: 'made a section', at: 1_000_000, undoneBy: null, undoneAt: null, ...over })

  it('shows an agent\'s latest step while it is recent', () => {
    expect(stepToShow([step()], 1_000_000 + 60_000, new Set())?.step).toBe('st-1')
  })
  it('stops showing it once it is old', () => {
    expect(stepToShow([step()], 1_000_000 + STEP_SHOWN_MS + 1, new Set())).toBeNull()
  })
  it('shows an undone step from when it was undone, with Redo', () => {
    expect(stepToShow([step({ undoneAt: 1_000_000 + STEP_SHOWN_MS })], 1_000_000 + STEP_SHOWN_MS + 60_000, new Set())?.undoneAt).toBe(1_000_000 + STEP_SHOWN_MS)
  })
  it('does not show a step this browser closed', () => {
    expect(stepToShow([step()], 1_000_000, new Set(['st-1']))).toBeNull()
  })
})
