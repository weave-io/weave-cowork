// Resolving frees the slot (ideas/thread-lifecycle, step 2 of mockups/cowork/thread-lifecycle.html): once a thread is done and its agent's turn
// has ended, the server suspends the agent's sandbox at once (reason "done"). The thread says so in a line under its outcome, and the sandbox's
// card says why it stopped.

/** What follows "fixer’s sandbox stopped: the thread is done." in the thread. */
export function stoppedLineDetail(pool: string | null | undefined): string {
  return `Its slot on ${pool ?? 'its pool'} is free; its workspace stays, so a follow-up picks up where it left off.`
}

/** The sandbox card's footer when it stopped because its thread is done. */
export function stoppedFooter(state: 'suspending' | 'suspended'): string {
  return state === 'suspending' ? 'Stopping: the thread is done.'
    : 'Stopped: the thread is done. Its workspace is kept, so a follow-up picks up where it left off.'
}
