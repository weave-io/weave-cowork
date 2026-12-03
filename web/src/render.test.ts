// @vitest-environment jsdom
import { describe, expect, it } from 'vitest'
import { plainText, renderBody, renderDocument } from './render'

describe('renderBody', () => {
  describe('HTML in a post', () => {
    const html = () => renderBody('<img src=x onerror=1> <script>alert(1)</script>')

    it('shows a script as text instead of running it', () => {
      expect(html()).not.toContain('<script')
      expect(html()).toContain('&lt;script&gt;')
    })

    it('renders no image tag', () => {
      expect(html()).not.toContain('<img')
    })
  })

  describe('mentions', () => {
    const html = () => renderBody('hi @reviewer and @nobody, mail rosa@lumen.example', new Set(['reviewer', 'lumen']))

    it('highlights a known member', () => {
      expect(html()).toContain('<span class="mention">@reviewer</span>')
    })

    it('leaves an unknown handle alone', () => {
      expect(html()).not.toContain('mention">@nobody')
    })

    it('leaves a known handle inside an email address alone', () => {
      expect(html()).not.toContain('mention">@lumen')
    })
  })

  describe('fenced code', () => {
    const html = () => renderBody('```ts\nif (a < b) { return "x" }\n```')

    it('is escaped', () => {
      expect(html()).toContain('&lt;')
    })

    it('is kept in a block that says its language', () => {
      expect(html()).toContain('<pre class="hljs" data-lang="ts">')
    })

    it('is highlighted', () => {
      expect(html()).toContain('hljs-keyword')
    })
  })

  describe('GitHub-flavoured markdown', () => {
    const html = () => renderBody('### Short version\n\n- Tallyrate refunds per line\n- Levy.io recalculates\n\n| Provider | Rounding |\n|---|:-:|\n| Tallyrate | half-even |\n\nSee `roundTax` and [the docs](https://docs.tallyrate.example).')

    it.each([
      ['a heading', '<h3>Short version</h3>'],
      ['a list', '<li>Tallyrate refunds per line</li>'],
      ['a table that scrolls on its own', '<div class="table-wrap"><table>'],
      ['a table\'s header', '<th>Provider</th>'],
      ['a table\'s alignment', '<td style="text-align:center">half-even</td>'],
      ['inline code', '<code>roundTax</code>'],
    ])('renders %s', (_what, expected) => {
      expect(html()).toContain(expected)
    })

    it('renders a link that opens in a new tab', () => {
      expect(html()).toMatch(/<a href="https:\/\/docs\.tallyrate\.example" target="_blank" rel="noopener noreferrer nofollow">the docs<\/a>/)
    })
  })

  describe('task lists, quotes and bare links', () => {
    const html = () => renderBody('- [x] Read src/tax.ts\n- [ ] Check the sandbox\n\n> quoted\n\nhttps://example.com/x')

    it('marks a done task', () => {
      expect(html()).toContain('class="task-list-item task-list-item--done"')
    })

    it('marks an open task', () => {
      expect(html()).toContain('class="task-list-item"')
    })

    it('doesn\'t show the task\'s brackets', () => {
      expect(html()).not.toContain('[x]')
    })

    it('renders a quote', () => {
      expect(html()).toContain('<blockquote>')
    })

    it('links a bare address', () => {
      expect(html()).toContain('href="https://example.com/x"')
    })
  })

  describe('what a post may not load or run', () => {
    const html = () => renderBody('[click](javascript:alert(1)) ![chart](https://tracker.example/p.png)')

    it('makes no script link', () => {
      expect(html()).not.toContain('href="javascript:')
    })

    it('loads no image', () => {
      expect(html()).not.toContain('<img')
    })

    it('links the image instead', () => {
      expect(html()).toContain('href="https://tracker.example/p.png"')
    })
  })
})

describe('renderDocument', () => {
  const html = () => renderDocument('# Report\n\n![chart](img/chart.png) ![abs](https://elsewhere.example/x.png)', '/a/1-1-9-sig/')

  it('loads a markdown artifact\'s own images from its signed address', () => {
    expect(html()).toContain('<img src="/a/1-1-9-sig/img/chart.png" alt="chart">')
  })

  it('renders the markdown', () => {
    expect(html()).toContain('<h1>Report</h1>')
  })
})

describe('plainText', () => {
  it('reads markdown as plain text for previews', () => {
    expect(plainText('### Short version\n- **Tallyrate** refunds per line, see [docs](https://x.example) and `roundTax`')).toBe('Short version Tallyrate refunds per line, see docs and roundTax')
  })
})
