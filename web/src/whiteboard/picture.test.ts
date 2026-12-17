import { describe, expect, it } from 'vitest'
import * as Y from 'yjs'
import { addPart, readBoard } from './layout'
import { boardPicture, fileName, pictureName, pictureParts, wrap } from './picture'
import { retryFlow, ROSA } from './retry-flow'

const board = () => readBoard(retryFlow())
const ids = (svg: string) => [...svg.matchAll(/data-id="([a-z][0-9]+)"/g)].map(m => m[1])

describe('pictureParts', () => {
  it('gives a selected section with what it holds and the arrows between them', () => {
    const shown = pictureParts(board(), ['s1']).map(p => p.id)

    expect(shown).toEqual(['s1', 'k1', 'a1', 'a2', 'a3', 'a4', 'b1', 'b2', 'b3', 'b4', 'b5', 't1'])
  })

  it('leaves out an arrow whose other end isn\'t in the picture', () => {
    const shown = pictureParts(board(), ['b1', 'b2', 'b3']).map(p => p.id)

    expect(shown).toEqual(['a1', 'a2', 'b1', 'b2', 'b3'])
  })

  it('gives the whole board when nothing is selected', () => {
    expect(pictureParts(board(), []).length).toBe(board().length)
  })
})

describe('boardPicture', () => {
  it('draws only the parts it is given, each with its id', () => {
    const { svg } = boardPicture(pictureParts(board(), ['s1']))

    expect(ids(svg)).toContain('b3')
    expect(ids(svg)).not.toContain('n1')
  })

  it('frames what it draws with the section\'s name above it and a margin around', () => {
    const { svg, width, height } = boardPicture(pictureParts(board(), ['s1']), { margin: 32 })

    expect([width, height]).toEqual([790 + 64, 400 + 28 + 64])
    expect(svg).toContain(`viewBox="18 0 ${width} ${height}"`)
  })

  it('shows an image as the picture it is given, inlined', () => {
    const { svg } = boardPicture(board(), { images: new Map([['i1', 'data:image/png;base64,AAAA']]) })

    expect(svg).toContain('href="data:image/png;base64,AAAA"')
  })

  it('shows an image without its picture as a frame with its name', () => {
    const { svg } = boardPicture(board())

    expect(svg).not.toContain('<image')
    expect(svg).toContain('office-whiteboard.jpg')
  })

  it('escapes text, so a sticky can\'t break the picture', () => {
    const doc = new Y.Doc()
    addPart(doc, 'sticky', { x: 0, y: 0, w: 170, h: 130, text: '<script>&"', by: ROSA })

    expect(boardPicture(readBoard(doc)).svg).toContain('&lt;script&gt;&amp;&quot;')
  })

  it('uses no CSS variables and no foreign objects, so any viewer and a canvas can draw it', () => {
    const { svg } = boardPicture(board())

    expect(svg).not.toMatch(/var\(--|foreignObject/)
  })
})

describe('wrap', () => {
  const ten = (t: string) => t.length * 10

  it('breaks text into lines that fit', () => {
    expect(wrap('Card declined twice today', 120, 10, 400, 5, ten)).toEqual(['Card', 'declined', 'twice today'])
  })

  it('cuts the last line it has room for with an ellipsis', () => {
    expect(wrap('one two three four', 90, 10, 400, 2, ten)).toEqual(['one two', 'three…'])
  })
})

describe('names', () => {
  it('calls a picture of one section by the section\'s name', () => {
    expect(pictureName(board(), ['s1'])).toBe('Happy path')
  })

  it('calls a picture of a few parts by how many', () => {
    expect(pictureName(board(), ['n1', 'n2'])).toBe('2 parts')
  })

  it('makes a file name from words', () => {
    expect(fileName('Happy path · Retry flow')).toBe('happy-path-retry-flow')
  })
})
