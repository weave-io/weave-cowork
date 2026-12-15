/** One stretch of words in a diff between two versions of a message. */
export interface DiffPart { text: string; kind: 'same' | 'added' | 'removed' }

/** The words that stayed, came in and went out from one version of a message to the next (a longest common subsequence over words, keeping
 * the spaces with the words before them). */
export function wordDiff(before: string, after: string): DiffPart[] {
  const a = before.match(/\S+\s*/g) ?? [], b = after.match(/\S+\s*/g) ?? []
  const key = (w: string) => w.trimEnd()
  const n = a.length, m = b.length
  const lcs: number[][] = Array.from({ length: n + 1 }, () => new Array(m + 1).fill(0))
  for (let i = n - 1; i >= 0; i--) for (let j = m - 1; j >= 0; j--)
    lcs[i][j] = key(a[i]) === key(b[j]) ? lcs[i + 1][j + 1] + 1 : Math.max(lcs[i + 1][j], lcs[i][j + 1])
  const parts: DiffPart[] = []
  const push = (text: string, kind: DiffPart['kind']) => {
    const last = parts[parts.length - 1]
    if (last && last.kind === kind) last.text += text; else parts.push({ text, kind })
  }
  let i = 0, j = 0
  while (i < n && j < m) {
    if (key(a[i]) === key(b[j])) { push(b[j], 'same'); i++; j++ }
    else if (lcs[i + 1][j] >= lcs[i][j + 1]) push(a[i++], 'removed')
    else push(b[j++], 'added')
  }
  while (i < n) push(a[i++], 'removed')
  while (j < m) push(b[j++], 'added')
  return parts
}
