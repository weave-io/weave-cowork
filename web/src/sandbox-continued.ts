// A thread that continues an archived one (thread archive, Continue in a new thread): its agent's new sandbox starts its branch from the archived
// thread's kept workspace, on the pool that has it. When that pool was removed, the work it never pushed went with it, and the sandbox starts on
// another pool from the branch as the repository has it. While that pool is only offline, the sandbox waits for it: the agent then gets a new
// sandbox and a new harness session from the archived thread's commits, so it doesn't pick up where it was; it reads the archived thread instead.

/** The sandbox card's footer when the pool with the archived thread's workspace was removed: while it waits for another pool, and once it runs. */
export function keptWorkLost(pool: string, handle: string, state: 'waiting' | 'running'): string {
  const lost = `${pool} was removed with the archived thread’s workspace, so anything it never pushed went with it.`
  return state === 'waiting' ? `${lost} ${handle} starts on another pool, from the branch as the repository has it. Replies sent now wait in order.`
    : `${lost} ${handle} started from the branch as the repository has it.`
}

/** The sandbox card's footer while the pool with the archived thread's workspace is offline (after "Offline since …"): it waits for that pool. */
export function keptWorkWaits(pool: string, handle: string): string {
  return `The archived thread’s work is on ${pool}. When ${pool} is back, ${handle} starts a new sandbox from it. Replies sent now wait in order.`
}
