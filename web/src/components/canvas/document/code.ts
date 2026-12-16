// A code document's parts, kept out of the component so they're testable: its shared text's name, the language a file's name or its declared
// language picks, what a caret is doing in words ("in split.ts, line 14"), and the caret back in view after a refused change is taken back.
import type { Extension } from '@codemirror/state'
import { ViewPlugin } from '@codemirror/view'
import type { SharedDocument } from '@/documents'
import { javascript } from '@codemirror/lang-javascript'
import { python } from '@codemirror/lang-python'
import { json } from '@codemirror/lang-json'
import { css } from '@codemirror/lang-css'
import { html } from '@codemirror/lang-html'
import { markdown } from '@codemirror/lang-markdown'

export const CODE_TEXT = 'code'

const BY_EXTENSION: Record<string, string> = {
  ts: 'typescript', tsx: 'typescript', mts: 'typescript', cts: 'typescript', js: 'javascript', jsx: 'javascript', mjs: 'javascript', cjs: 'javascript',
  py: 'python', json: 'json', css: 'css', html: 'html', htm: 'html', vue: 'html', md: 'markdown', markdown: 'markdown', txt: 'text',
}
/** The language of a file by its name (split.ts → typescript); null when CoWork doesn't highlight it. */
export const languageOfFile = (name: string) => BY_EXTENSION[name.split('.').pop()?.toLowerCase() ?? ''] ?? null

/** CodeMirror's support for a language, by its name or a file extension (typescript or ts). */
export function languageOf(language: string | null): Extension[] {
  switch (language ? BY_EXTENSION[language.toLowerCase()] ?? language.toLowerCase() : null) {
    case 'typescript': return [javascript({ typescript: true, jsx: true })]
    case 'javascript': return [javascript({ jsx: true })]
    case 'python': return [python()]
    case 'json': return [json()]
    case 'css': return [css()]
    case 'html': return [html()]
    case 'markdown': return [markdown()]
    default: return []
  }
}

/** What someone on a line is doing, in words for a face's tooltip and the follow bar. */
export const lineLabel = (title: string, line: number, typing: boolean, agent = false) =>
  `${typing ? (agent ? 'writing in' : 'typing in') : 'in'} ${title}, line ${line}`

/** When the document takes a refused change of this person's back out (a paste too big for one edit), the editor brings its caret back into
 *  view, as an undo does: y-codemirror applies the take-back like anyone else's change, which leaves the view where the change ended. */
export const caretBackInView = (shared: Pick<SharedDocument, 'onTakenBack'>): Extension =>
  ViewPlugin.define(view => ({ destroy: shared.onTakenBack(() => view.dispatch({ scrollIntoView: true })) }))
