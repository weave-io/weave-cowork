// A thread that continues an archived one (thread archive, Continue in a new thread): its agent's new sandbox starts its branch from the archived
// thread's kept workspace, on the pool that has it. When that pool was removed, the work it never pushed went with it, and the sandbox starts on
// another pool from the branch as the repository has it.

/** The sandbox card's footer when the pool with the archived thread's workspace was removed: while it waits for another pool, and once it runs. */
export function keptWorkLost(pool: string, handle: string, state: 'waiting' | 'running'): string {
  const lost = `${pool} was removed with the archived thread’s workspace, so anything it never pushed went with it.`
  return state === 'waiting' ? `${lost} ${handle} starts on another pool, from the branch as the repository has it. Replies sent now wait in order.`
    : `${lost} ${handle} started from the branch as the repository has it.`
}
