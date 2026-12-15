import { describe, expect, it } from 'vitest'
import { wordDiff } from './edits'

describe('wordDiff', () => {
  it('marks the words added at the end', () => {
    expect(wordDiff('check the refunds', 'check the refunds against the cart').map(p => [p.kind, p.text.trim()])).toEqual([['same', 'check the refunds'], ['added', 'against the cart']])
  })
  it('marks a word swapped for another as removed, then added', () => {
    expect(wordDiff('round per line', 'round per order').map(p => [p.kind, p.text.trim()])).toEqual([['same', 'round per'], ['removed', 'line'], ['added', 'order']])
  })
  it('is all the same when nothing changed', () => {
    expect(wordDiff('the refunds', 'the refunds')).toEqual([{ text: 'the refunds', kind: 'same' }])
  })
})
