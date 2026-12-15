// Services (Identity): what the web app says about a service's post. A service is never a member; see store.authorById.

/** What a service's token said about the job that posted (the post's meta.service): its workflow, ref and run, as the issuer's preset reads them. */
export interface ServiceFrom { workflow?: string; ref?: string; run?: string; repository?: string; environment?: string }

/** A git ref as people say it: refs/heads/main is "main", refs/tags/v2 is "v2"; anything else as it is. */
export const shortRef = (ref: string) => ref.replace(/^refs\/(heads|tags)\//, '')

/** The words after a service's name on its post: "from deploy.yml on main", "from deploy.yml", "on main"; null when the token said neither. */
export function fromLine(from: ServiceFrom | null | undefined): string | null {
  const workflow = from?.workflow, ref = from?.ref ? shortRef(from.ref) : null
  if (workflow && ref) return `from ${workflow} on ${ref}`
  if (workflow) return `from ${workflow}`
  if (ref) return `on ${ref}`
  return null
}
