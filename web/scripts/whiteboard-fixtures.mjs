// The whiteboard the server's tests read (tests/CoWork.Server.Tests/Fixtures/whiteboards): Rosa's "Retry flow" as the web's layout writes it
// (src/whiteboard/retry-flow.ts, src/whiteboard/layout.ts), and what the web reads back from it, so the server's reader (WhiteboardLayout.cs)
// is tested on a board the browser made. Run it again after changing the layout or the board, and commit what it writes:
//   bun scripts/whiteboard-fixtures.mjs     writes retry-flow.yjs (the board's Yjs state) and retry-flow.json (its parts, as readBoard reads them)
import * as Y from 'yjs'
import { retryFlow } from '../src/whiteboard/retry-flow.ts'
import { readBoard } from '../src/whiteboard/layout.ts'
import { mkdirSync, writeFileSync } from 'node:fs'
import { join, dirname } from 'node:path'
import { fileURLToPath } from 'node:url'

const here = dirname(fileURLToPath(import.meta.url))
const fixtures = join(here, '../../tests/CoWork.Server.Tests/Fixtures/whiteboards')
mkdirSync(fixtures, { recursive: true })
const doc = retryFlow()
writeFileSync(join(fixtures, 'retry-flow.yjs'), Y.encodeStateAsUpdate(doc))
writeFileSync(join(fixtures, 'retry-flow.json'), '[\n' + readBoard(doc).map(p => `  ${JSON.stringify(p)}`).join(',\n') + '\n]\n')
console.log('wrote retry-flow.yjs and retry-flow.json')
