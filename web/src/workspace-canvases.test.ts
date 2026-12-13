import { describe, expect, it } from 'vitest'
import { diffLines } from './workspace-canvases'

describe('a file\'s diff in the Changes canvas', () => {
  it('numbers each line in the old and the new file from its hunk header', () => {
    const lines = diffLines('@@ -4,3 +4,4 @@ export async function taxFor() {\n   const a = 1\n-  return round(a)\n+  if (flags.levyTax) return levy(a)\n+  return round(a)\n }')

    expect(lines.map(l => [l.kind, l.old, l.new])).toEqual([
      ['hunk', null, null], ['same', 4, 4], ['del', 5, null], ['add', null, 5], ['add', null, 6], ['same', 6, 7],
    ])
  })

  it('keeps git\'s note about a missing newline as a note, not a line of the file', () => {
    const lines = diffLines('@@ -1 +1 @@\n-a\n\\ No newline at end of file\n+b')

    expect(lines.map(l => l.kind)).toEqual(['hunk', 'del', 'note', 'add'])
  })

  it('starts again at each hunk\'s own numbers', () => {
    const lines = diffLines('@@ -1,1 +1,1 @@\n-x\n+y\n@@ -40,1 +40,2 @@\n z\n+w')

    expect(lines.filter(l => l.kind === 'add').map(l => l.new)).toEqual([1, 41])
  })
})
