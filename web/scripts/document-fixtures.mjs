// The documents the server's tests read (tests/CoWork.Server.Tests/Fixtures/documents): for each Markdown file there, what the browser's
// editor makes of it, so the server reads and writes the same documents (DocumentText.cs). Run it again after changing a fixture or upgrading
// yjs, y-prosemirror, prosemirror-markdown or the editor's schema (src/components/canvas/document/markdown.ts), and commit what it writes:
//   bun scripts/document-fixtures.mjs            writes <name>.json (ProseMirror's JSON of the Markdown, as prosemirror-markdown parses it)
//                                                 and <name>.yjs (that document as y-prosemirror writes it into a Yjs document)
//   bun scripts/document-fixtures.mjs <dir>      checks the server's side the other way: each <dir>/<name>.yjs (a Yjs document the server
//                                                 made from <name>.md) opens in y-prosemirror as the document prosemirror-markdown parses
// A code file (any other extension, like split.ts) becomes <file>.yjs: its text in a Y.Text named "code", as y-codemirror.next binds it.
import * as Y from 'yjs'
import { prosemirrorToYXmlFragment, yXmlFragmentToProseMirrorRootNode } from 'y-prosemirror'
import { markdownParser, schema } from '../src/components/canvas/document/markdown.ts'
import { readdirSync, readFileSync, writeFileSync, existsSync } from 'node:fs'
import { join, dirname } from 'node:path'
import { fileURLToPath } from 'node:url'

const here = dirname(fileURLToPath(import.meta.url))
const fixtures = join(here, '../../tests/CoWork.Server.Tests/Fixtures/documents')
const check = process.argv[2]
let failed = 0
if (!check) for (const file of readdirSync(fixtures).filter(f => !/\.(md|json|yjs)$/.test(f))) {
  const doc = new Y.Doc()
  doc.getText('code').insert(0, readFileSync(join(fixtures, file), 'utf8'))
  writeFileSync(join(fixtures, `${file}.yjs`), Y.encodeStateAsUpdate(doc))
  console.log(`wrote ${file}.yjs`)
}
for (const file of readdirSync(fixtures).filter(f => f.endsWith('.md'))) {
  const name = file.slice(0, -3)
  const parsed = markdownParser.parse(readFileSync(join(fixtures, file), 'utf8'))
  if (!check) {
    const doc = new Y.Doc()
    prosemirrorToYXmlFragment(parsed, doc.getXmlFragment('prosemirror'))
    writeFileSync(join(fixtures, `${name}.json`), JSON.stringify(parsed.toJSON(), null, 2) + '\n')
    writeFileSync(join(fixtures, `${name}.yjs`), Y.encodeStateAsUpdate(doc))
    console.log(`wrote ${name}.json and ${name}.yjs`)
    continue
  }
  const made = join(check, `${name}.yjs`)
  if (!existsSync(made)) { console.log(`${name}: no ${made}`); failed++; continue }
  const doc = new Y.Doc()
  Y.applyUpdate(doc, readFileSync(made))
  const opened = yXmlFragmentToProseMirrorRootNode(doc.getXmlFragment('prosemirror'), schema)
  if (opened.eq(parsed)) console.log(`${name}: the server's document opens in the browser as the same document`)
  else { failed++; console.log(`${name}: differs\n  browser: ${JSON.stringify(parsed.toJSON())}\n  server:  ${JSON.stringify(opened.toJSON())}`) }
}
process.exit(failed ? 1 : 0)
