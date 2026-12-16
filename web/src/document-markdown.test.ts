import { describe, expect, it } from 'vitest'
import { changeBetween, fromMarkdown, toMarkdown } from './components/canvas/document/markdown'
import { placesIn } from './components/canvas/document/suggestions'

const refunds = '| Order | Customer | Amount |\n| :--- | :---: | ---: |\n| LL-1042 | Rosa \\| Lumen | **€48.00** |\n| LL-1043 | Sam |  |'

describe('a table in a document', () => {
  it('reads a pipe table as a table of cells', () => {
    const table = fromMarkdown(refunds).firstChild!
    expect([table.type.name, table.childCount, table.firstChild!.firstChild!.type.name, table.child(1).child(1).textContent]).toEqual(['table', 3, 'table_header', 'Rosa | Lumen'])
  })

  it('keeps each column\'s alignment', () => {
    const header = fromMarkdown(refunds).firstChild!.firstChild!
    expect([0, 1, 2].map(i => header.child(i).attrs.align)).toEqual(['left', 'center', 'right'])
  })

  it('writes it back as the same pipe table', () => expect(toMarkdown(fromMarkdown(refunds))).toBe(refunds))
})

describe('Markdown as the server writes it', () => {
  it('writes bullets as "-"', () => expect(toMarkdown(fromMarkdown('* one\n* two'))).toBe('- one\n- two'))
})

describe('a person\'s draft, as a suggestion', () => {
  const spec = fromMarkdown('# Split payments\n\n## Rounding\n\nThe cent goes on the first card.\n\n## Refunds\n\nNewest card first.')

  it('quotes the paragraph they changed, and what it became', () => {
    const draft = fromMarkdown('# Split payments\n\n## Rounding\n\nThe cent goes on the larger share.\n\n## Refunds\n\nNewest card first.')
    expect(changeBetween(spec, draft)).toEqual({ find: 'The cent goes on the first card.', replace: 'The cent goes on the larger share.' })
  })

  it('quotes everything from the first block they changed to the last', () => {
    const draft = fromMarkdown('# Split payments\n\n## Rounding\n\nThe cent goes on the larger share.\n\n## Refunds\n\nOldest card first.')
    expect(changeBetween(spec, draft)!.find).toBe('The cent goes on the first card.\n\n## Refunds\n\nNewest card first.')
  })

  it('quotes a block they only added with the block before it', () => {
    const draft = fromMarkdown('# Split payments\n\n## Rounding\n\nThe cent goes on the first card.\n\nShares are in the order\'s currency.\n\n## Refunds\n\nNewest card first.')
    expect(changeBetween(spec, draft)).toEqual({ find: 'The cent goes on the first card.', replace: 'The cent goes on the first card.\n\nShares are in the order\'s currency.' })
  })

  it('is nothing when nothing changed', () => expect(changeBetween(spec, spec)).toBeNull())
})

describe('a suggestion across paragraphs', () => {
  const blocks = ['Rounding', 'The cent goes on the first card.', 'Refunds', 'Newest card first.']

  it('is underlined in each paragraph it covers', () => {
    expect(placesIn(blocks, 'the first card.\n\n## Refunds\n\nNewest card')).toEqual([
      { block: 1, from: 17, to: 32 }, { block: 2, from: 0, to: 7 }, { block: 3, from: 0, to: 11 }])
  })

  it('in one paragraph is underlined there', () => expect(placesIn(blocks, 'first card')).toEqual([{ block: 1, from: 21, to: 31 }]))

  it('isn\'t underlined where it doesn\'t run on from one paragraph to the next', () => expect(placesIn(blocks, 'Rounding\n\nNewest card first.')).toBeNull())
})

describe('a suggestion, in words', () => {
  it('replaces whole words', async () => {
    const { changeWords } = await import('./components/canvas/document/suggestions')
    expect(changeWords({ find: 'Refunds go back newest card first.', replace: 'Refunds go back oldest card first.' }).filter(p => p.kind !== 'same').map(p => p.text)).toEqual(['newest', 'oldest'])
  })
})

describe('adding a row to a table', () => {
  it('gives the new row its columns\' alignment, and puts the caret in its first cell', async () => {
    const { EditorState, TextSelection } = await import('prosemirror-state')
    const { commands, schema } = await import('./components/canvas/document/rich')
    const doc = fromMarkdown(refunds)
    let inLastRow = -1
    doc.descendants((node, pos) => { if (node.textContent === 'LL-1043' && node.type.name === 'table_cell') inLastRow = pos + 1 })
    let state = EditorState.create({ schema, doc, selection: TextSelection.create(doc, inLastRow) })
    commands.addRow(state, tr => { state = state.apply(tr) })
    const table = state.doc.firstChild!, added = table.child(3)
    expect([[0, 1, 2].map(i => added.child(i).attrs.align), state.selection.$from.parent === added.child(0)]).toEqual([['left', 'center', 'right'], true])
  })
})
