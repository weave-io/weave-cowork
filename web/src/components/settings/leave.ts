import type { Router } from 'vue-router'
import { returnTo } from '../../settings'
import { navOpen } from '../../layout'

/** "← <server name>": back to where you were before Settings (a channel, a thread, Activity…), or the start. */
export function leaveSettings(router: Router) {
  navOpen.value = false
  router.push(returnTo.value ?? '/')
}
