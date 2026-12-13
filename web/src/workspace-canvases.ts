// Canvases that show an agent's workspace live (pluggable canvas, slice 4): their body isn't state in versions but what the agent's runner says
// now, asked through the server (GET /api/canvases/{id}/changes). The live line's canvas-live says the agent worked in the thread, so whoever
// shows one asks again. One question at a time per canvas; a call while one is out asks again once it's back, so the last word is never missed.
import { reactive } from 'vue'
import { get } from './api'

export interface WorkspaceFileChange {
  path: string; status: 'added' | 'modified' | 'deleted' | 'renamed'; added: number; removed: number
  oldPath: string | null; binary: boolean; patch: string | null; patchCut: boolean
}
export interface WorkspaceChanges { branch: string | null; base: string | null; files: WorkspaceFileChange[]; added: number; removed: number; moreFiles: number; problem: string | null }
/** What the server answered: the changes (or the last ones it had), when it learnt them, who the canvas waits for while the runner is away,
 *  and why there's nothing to show (no git, the runner too old). */
export interface ChangesAnswer { canvasId: number; changes: WorkspaceChanges | null; at: number | null; waitingFor: string | null; problem: string | null }

export const workspaceCanvases = reactive({ changes: {} as Record<number, { data: ChangesAnswer | null; failed: boolean }> })

const asking = new Map<number, Promise<void>>()
const again = new Set<number>()

export function loadChanges(id: number): Promise<void> {
  if (asking.has(id)) { again.add(id); return asking.get(id)! }
  const p = get<ChangesAnswer>(`/canvases/${id}/changes`)
    .then(a => { workspaceCanvases.changes[id] = { data: a, failed: false } })
    .catch(() => { workspaceCanvases.changes[id] = { data: workspaceCanvases.changes[id]?.data ?? null, failed: true } })
    .finally(() => { asking.delete(id); if (again.delete(id)) void loadChanges(id) })
  asking.set(id, p)
  return p
}

/** The live line's canvas-live: the agent worked in the thread, so a workspace canvas this browser shows asks again. */
export function workspaceTouched(u: { id: number }) {
  if (workspaceCanvases.changes[u.id] || asking.has(u.id)) void loadChanges(u.id)
}

/** One line of a unified diff, with its numbers in the old and the new file. */
export interface DiffLine { kind: 'hunk' | 'add' | 'del' | 'same' | 'note'; old: number | null; new: number | null; text: string }

/** A file's hunks as lines with their numbers, from each "@@ -a,b +c,d @@" header on. Pure, so it's tested. */
export function diffLines(patch: string): DiffLine[] {
  const out: DiffLine[] = []
  let o = 0, n = 0
  for (const line of patch.split('\n')) {
    const h = /^@@ -(\d+)(?:,\d+)? \+(\d+)(?:,\d+)? @@/.exec(line)
    if (h) { o = +h[1]; n = +h[2]; out.push({ kind: 'hunk', old: null, new: null, text: line }); continue }
    if (line.startsWith('\\')) { out.push({ kind: 'note', old: null, new: null, text: line.slice(2) }); continue }     // "\ No newline at end of file"
    const mark = line[0], text = line.slice(1)
    if (mark === '+') out.push({ kind: 'add', old: null, new: n++, text })
    else if (mark === '-') out.push({ kind: 'del', old: o++, new: null, text })
    else if (mark === ' ') out.push({ kind: 'same', old: o++, new: n++, text })
  }
  return out
}
