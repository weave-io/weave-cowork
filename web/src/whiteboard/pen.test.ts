import { describe, expect, it } from 'vitest'
import { penPath } from './pen'

/** Every x,y pair in a path, as numbers. */
const coordinates = (d: string) => (d.match(/-?\d+(\.\d+)?/g) ?? []).map(Number)

describe('a pen stroke', () => {
  it('with no points draws nothing', () => {
    expect(penPath([])).toBe('')
  })

  it('is a closed outline, so it fills as ink', () => {
    const d = penPath([[0, 0], [40, 10], [80, 0]])
    expect([d.startsWith('M'), d.endsWith('Z')]).toEqual([true, true])
  })

  it('stays around the points it went through, a pen\'s width from them', () => {
    const xs = coordinates(penPath([[0, 0], [100, 0]])).filter((_, i) => i % 2 === 0)
    expect([Math.min(...xs) > -10, Math.max(...xs) < 110]).toEqual([true, true])
  })
})
