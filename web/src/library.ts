// Library (docs/build/library.md, slice 2; the prototype mockups/cowork/library-catalogue.html, "The librarian's job", option "A role"): a
// project's library, which a lead turns on, and the librarian role in it, held by the built-in librarian unless a lead gives it to another team
// agent enabled in the project. What GET /api/projects/{id}/library answers, and what Project settings › Library says about it.

export interface LibraryAgent { id: number; handle: string; displayName: string; builtIn: boolean }

export interface ProjectLibrary {
  on: boolean
  /** the team agent that holds the librarian role; null when nobody does */
  holder: LibraryAgent | null
  /** the role's last holder left (taken out of the project, or removed): the role waits to be given again */
  vacant: { handle: string | null; why: 'removed' | 'left the project' | string } | null
  /** who last turned it on or off or gave the role, and when */
  changedBy: string | null; changedAt: number | null
  /** a lead: only leads change it */
  canChange: boolean
  /** who answers for the librarian */
  leads: string[]
  /** the server's built-in librarian, once an admin has set it up */
  builtIn: LibraryAgent | null
  /** the team agents enabled in the project: who the role can go to */
  candidates: LibraryAgent[]
}

export type LibrarianState = 'holds' | 'vacant' | 'built-in-takes-it' | 'needs-setup'

/** The Librarian row: who holds the role, or why nobody does and what happens next. */
export function librarian(l: ProjectLibrary): { state: LibrarianState; text: string } {
  if (l.holder) return { state: 'holds', text: `@${l.holder.handle}${l.holder.builtIn ? ' (built in)' : ''}` }
  if (l.vacant) return { state: 'vacant', text: `Vacant: @${l.vacant.handle ?? 'its librarian'} ${l.vacant.why === 'removed' ? 'was removed' : 'left the project'}` }
  if (l.builtIn) return { state: 'built-in-takes-it', text: `@${l.builtIn.handle} (built in) takes it when the library is turned on` }
  return { state: 'needs-setup', text: 'An admin sets up the librarian first' }
}

/** The team agents the role can go to instead of whoever holds it. */
export const others = (l: ProjectLibrary): LibraryAgent[] => l.candidates.filter(c => c.id !== l.holder?.id)

/** Turning the library on gives the role to its holder, or to the built-in librarian; with neither, a lead gives the role first. */
export const canTurnOn = (l: ProjectLibrary): boolean => l.on || !!l.holder || !!l.builtIn

/** "Growth's leads: Rosa", "Growth's leads: Rosa and Alex". */
export function answersFor(project: string, leads: string[]): string {
  const names = leads.length < 2 ? leads.join('') : `${leads.slice(0, -1).join(', ')} and ${leads[leads.length - 1]}`
  return names ? `${project}'s leads: ${names}` : `${project}'s leads`
}
