// Diagram's flowcharts (src/CoWork.Server/Canvas/Packages/diagram/flowchart.js, which ships with CoWork): what it reads of Mermaid-style text,
// what it refuses and why, and that its layout keeps a top-to-bottom chart flowing down and a left-to-right one flowing right.
import { beforeAll, describe, expect, it } from 'vitest'

interface Node { id: string; label: string; shape: string; x: number; y: number }
interface Edge { from: string; to: string; style: string; arrow: boolean; label: string | null }
interface Flowchart {
  parse(text: string): { dir: string; nodes: Node[]; edges: Edge[] }
  layout(g: unknown): { nodes: Node[]; edges: Edge[]; width: number; height: number }
  render(l: unknown): string
}
let F: Flowchart
beforeAll(async () => {
  // @ts-expect-error a plain script beside the package's page, not a module: it sets globalThis.CoworkFlowchart
  await import('../../../src/CoWork.Server/Canvas/Packages/diagram/flowchart.js')
  F = (globalThis as unknown as { CoworkFlowchart: Flowchart }).CoworkFlowchart
})
const CHECKOUT = 'flowchart TD\n  cart[Cart] --> addr[Shipping address] --> tax{Tax quote}\n  tax -->|ok| pay(Payment)\n  tax -. retry .-> addr'
const thrown = (text: string) => { try { F.parse(text) } catch (e) { return e as { line: number | null; message: string } } throw new Error('it parsed') }

describe('parse', () => {
  it('reads a chain as one edge per link', () => {
    expect(F.parse('flowchart LR\n a --> b --> c').edges.map(e => `${e.from}>${e.to}`)).toEqual(['a>b', 'b>c'])
  })
  it('reads each node shape', () => {
    expect(F.parse('graph TD\n a[box] --- b(rounded) --- c{decision} --- d((circle)) --- e([stadium])').nodes.map(n => n.shape))
      .toEqual(['box', 'rounded', 'decision', 'circle', 'stadium'])
  })
  it('reads a label between pipes and between dashes', () => {
    expect(F.parse(CHECKOUT).edges.filter(e => e.label).map(e => [e.label, e.style])).toEqual([['ok', 'solid'], ['retry', 'dotted']])
  })
  it('names a node by its id until it has a label', () => {
    expect(F.parse('flowchart TD\n a --> b\n b[Payment]').nodes.map(n => n.label)).toEqual(['a', 'Payment'])
  })
  it('joins every node on one side of & to every node on the other', () => {
    expect(F.parse('flowchart TD\n a & b --> c').edges).toHaveLength(2)
  })
  it('skips comments and subgraphs', () => {
    expect(F.parse('flowchart TD\n %% the shop\n subgraph shop\n a --> b\n end').nodes.map(n => n.id)).toEqual(['a', 'b'])
  })
  it('refuses text without a flowchart header, on its first line', () => {
    expect(thrown('sequenceDiagram\n a->>b: hi')).toMatchObject({ line: 1 })
  })
  it('refuses a node whose label is never closed, on its line', () => {
    expect(thrown('flowchart TD\n a[Cart --> b')).toMatchObject({ line: 2, message: '"a[" isn\'t closed with ]' })
  })
})

describe('layout', () => {
  it('puts each node of a top-to-bottom chain below the one before', () => {
    const l = F.layout(F.parse('flowchart TD\n a --> b --> c'))
    expect(l.nodes[0].y < l.nodes[1].y && l.nodes[1].y < l.nodes[2].y).toBe(true)
  })
  it('puts each node of a left-to-right chain right of the one before', () => {
    const l = F.layout(F.parse('flowchart LR\n a --> b --> c'))
    expect(l.nodes[0].x < l.nodes[1].x && l.nodes[1].x < l.nodes[2].x).toBe(true)
  })
  it('lays out a chart with a cycle', () => {
    expect(F.layout(F.parse('flowchart TD\n a --> b --> c --> a')).nodes).toHaveLength(3)
  })
})

describe('render', () => {
  it('escapes what a label says', () => {
    expect(F.render(F.layout(F.parse('flowchart TD\n a["<script>"]')))).not.toContain('<script>')
  })
})
