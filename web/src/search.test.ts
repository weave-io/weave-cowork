import { describe, expect, it } from 'vitest'
import { highlight, plain, hasFilter, toggleFilter, resultPath, documentPath } from './search'

// The server marks a hit in a snippet with \u0002 … \u0003.
describe('highlight', () => {
  it('makes marked words hits and keeps the rest as text', () => {
    expect(highlight('roundTax \u0002rounds\u0003 each line, so a \u0002refund\u0003 drifts…')).toEqual([
      { text: 'roundTax ', hit: false }, { text: 'rounds', hit: true }, { text: ' each line, so a ', hit: false }, { text: 'refund', hit: true }, { text: ' drifts…', hit: false },
    ])
  })

  it.each([
    ['a snippet that is all hit', '\u0002Rounding\u0003', [{ text: 'Rounding', hit: true }]],
    ['HTML, as text', '<b>not html</b>', [{ text: '<b>not html</b>', hit: false }]],
    ['a hit in bold, without the stars', '**\u0002Refund\u0003**', [{ text: 'Refund', hit: true }]],
  ])('reads %s', (_what, snippet, parts) => {
    expect(highlight(snippet)).toEqual(parts)
  })
})

// a snippet's markdown reads as text
describe('plain', () => {
  it.each([
    ['bold', '…but **Vatbook does not support partial \u0002refunds\u0003 at all**—so', '…but Vatbook does not support partial \u0002refunds\u0003 at all—so'],
    ['italics, bold and code around hits', 'Rounds VAT *per line* before summing 2. **\u0002Refund\u0003** (`refundTotal` in \u0002refunds\u0003.ts', 'Rounds VAT per line before summing 2. \u0002Refund\u0003 (refundTotal in \u0002refunds\u0003.ts'],
    ['a heading', '### \u0002Refund\u0003 rounding', '\u0002Refund\u0003 rounding'],
    ['stars and underscores that aren\'t markdown, kept', '2 * 3 and snake_case_name stay', '2 * 3 and snake_case_name stay'],
  ])('takes out %s', (_what, snippet, text) => {
    expect(plain(snippet)).toBe(text)
  })
})

// chips add a filter and take it out again
describe('toggleFilter', () => {
  it.each([
    ['adds a filter after the words', 'refund rounding', 'is:thread', 'refund rounding is:thread '],
    ['adds a filter to an empty search', '', 'from:@reviewer', 'from:@reviewer '],
    ['takes out a filter that is there, whatever its case', 'refund from:@Reviewer rounding', 'from:@reviewer', 'refund rounding'],
  ])('%s', (_what, query, filter, toggled) => {
    expect(toggleFilter(query, filter)).toBe(toggled)
  })
})

describe('hasFilter', () => {
  it('finds a filter whatever its case', () => {
    expect(hasFilter('refund IN:#checkout-app', 'in:#checkout-app')).toBe(true)
  })

  it('doesn\'t take a longer filter for the one asked about', () => {
    expect(hasFilter('refund in:#checkout-apps', 'in:#checkout-app')).toBe(false)
  })
})

describe('resultPath', () => {
  it('opens the channel at a post', () => {
    expect(resultPath({ channelId: 2, threadId: null, postId: 7 })).toBe('/c/2?post=7')
  })

  it('opens the thread at a reply', () => {
    expect(resultPath({ channelId: 2, threadId: 5, postId: 9 })).toBe('/c/2/t/5?post=9')
  })
})

describe('documentPath', () => {
  it('opens a document beside its thread', () => {
    expect(documentPath({ kind: 'document', channelId: 2, threadId: 9, canvasId: 14, artifactId: null })).toBe('/c/2/threads/9?canvas=14')
  })

  it('opens an artifact beside its thread', () => {
    expect(documentPath({ kind: 'artifact', channelId: 2, threadId: 9, canvasId: null, artifactId: 3 })).toBe('/c/2/threads/9?a=3')
  })
})
