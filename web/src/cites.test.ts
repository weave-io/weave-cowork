import { describe, expect, it } from 'vitest'
import { chipsInto, citeChip, citesOf } from './cites'
import { store } from './store'

describe('cites in an agent’s answer', () => {
  it('marks where each cite stands, so the sentence around it keeps reading', () => {
    expect(citesOf('[Post 3] identifies that the export re-derives VAT.').text).toBe('\uE0003\uE001 identifies that the export re-derives VAT.')
  })

  it('lists each post it cites once, in the order first cited', () => {
    expect(citesOf('Sam said so [post 221]. Rosa asked [post 223] and fixer agreed [post 221].').ids).toEqual([221, 223])
  })

  it('reads the spellings models write besides [post 221]', () => {
    expect(citesOf('One [post:221], two [Post #223].').ids).toEqual([221, 223])
  })

  it('leaves an answer that cites nothing as it is', () => {
    expect(citesOf('In plain words: refunds will match the cart.')).toEqual({ text: 'In plain words: refunds will match the cart.', ids: [] })
  })

  it('leaves a markdown link whose text looks like a cite a link', () => {
    expect(citesOf('See [post 221](https://lumen.example/221).').ids).toEqual([])
  })

  it('leaves a whiteboard’s cites to the whiteboard', () => {
    expect(citesOf('It retries whatever the decline was [b2].').ids).toEqual([])
  })

  it('puts a chip where each cite was in the rendered answer', () => {
    expect(chipsInto('<p>\uE0003\uE001 identifies it.</p>', id => `<button data-cite="${id}"></button>`)).toBe('<p><button data-cite="3"></button> identifies it.</p>')
  })

  it('leaves a code block’s text as it was written', () => {
    expect(chipsInto('<pre class="hljs"><code>grep "\uE0003\uE001"</code></pre>', () => '<button></button>')).toBe('<pre class="hljs"><code>grep "[post 3]"</code></pre>')
  })
})

describe('a cite’s chip', () => {
  const sams = { id: 5, channelId: 3, threadId: 1, authorId: 3, createdAt: 0 }

  it('says only the id of a post this person can’t see, and opens nothing', () => {
    expect(citeChip(61, null)).toMatch(/^<span [^>]*>post 61<\/span>$/)
  })

  it('escapes the author’s name', () => {
    store.members = [{ id: 3, kind: 'person', handle: 'sam', displayName: '<b>Sam</b>', removed: false, role: null, ownerId: null, about: null, online: true, harnessCommand: null, agentFolder: null, runnerHost: null, connected: false }]

    expect(citeChip(5, sams)).toContain('&lt;b&gt;Sam&lt;/b&gt;')
  })
})
