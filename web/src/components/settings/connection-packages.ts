// What a connection package declares, as the server reads it from connection.json (ConnectionPackagesApi), and the sentences the install sheet
// shows for it (mockups/cowork/connection-packages.html, step 1: Reaches, Connects as, A resource is, How a call names one, Writes, Who asked
// goes in). Nothing here names a service: every word comes from the package.
export interface PackageTool { name: string; description: string; writes: boolean; asks: boolean; resource: string | null; placedByService: boolean }
export interface PackageDeclares {
  id: string; version: string; title: string; publisher: string | null; summary: string | null; icon: string | null; shipsWithCoWork: boolean
  /** a package with its own connection service: its name (ledger-service); null for one over a hosted MCP server */
  service: string | null
  reaches: string[]
  connects: { authorize: string; scopes: string; extras: string[] } | null
  resource: { one: string; many: string; listedBy: string | null; matchedBy: string[]; namedBy: string[]; patterns: boolean; accountWide?: string | null
    /** arguments that name something only the service can place (a file), and the tool CoWork asks first */
    lookups?: { arguments: string[]; tool: string; read: string }[] }
  account: string | null
  /** the account is the sign-in's own (its ID token), for a service with no tool that says whom CoWork acts as */
  accountFromSignIn?: boolean
  tools: PackageTool[]
  unknownWrites: boolean
  whoAsked: { tool: string; into: string }[]
  words: number
}

const list = (xs: string[]) => xs.length <= 1 ? xs.join('') : `${xs.slice(0, -1).join(', ')} and ${xs[xs.length - 1]}`

/** How one of a service package's tools names its resource, writes and asks, in a few words. */
export function toolLine(t: PackageTool, one: string): string {
  const names = t.resource ? `names its ${one} (${t.resource})` : t.placedByService ? `its service says which ${one}` : `names no ${one}`
  return `${t.writes ? 'writes' : 'reads'} · ${names}${t.asks ? ' · always asks' : ''}`
}

/** The install sheet's rows for what a package declares. */
export function packageRows(p: PackageDeclares): { k: string; v: string }[] {
  if (p.service) return [
    { k: 'Reaches', v: `No hosted MCP server. ${p.service}, the package's own process, carries out its tools. It connects out to this server, like a pool.` },
    { k: 'Connects as', v: `${p.service}'s own credential, kept where it runs. CoWork never sees it, and nor does any sandbox.` },
    { k: 'A resource is', v: `A ${p.resource.one}, as ${p.service} says what it reaches. Leads give projects ${p.resource.many} one by one.` },
    { k: 'Tools', v: p.tools.map(t => `${t.name}: ${toolLine(t, p.resource.one)}`).join('; ') + '.' },
    { k: 'Who asked goes in', v: p.whoAsked.length ? list(p.whoAsked.map(w => `${w.tool}'s ${w.into}`)) + '.' : "Nowhere in the service: CoWork's own record says who asked." },
  ]
  return [
    { k: 'Reaches', v: `${p.reaches.length > 1 ? 'Its hosted MCP servers' : 'Its hosted MCP server'} at ${list(p.reaches)}. Nothing of the package runs on this server.` },
    { k: 'Connects as', v: `The company, by OAuth on ${p.connects?.authorize}${p.connects?.scopes ? `, asking for ${p.connects.scopes}` : ''}${p.connects?.extras.length ? ` (${p.connects.extras.join(', ')})` : ''}. CoWork keeps the token, encrypted. Never a person's login.` },
    { k: 'Its account', v: p.accountFromSignIn ? 'The account that signs in when an admin connects it: CoWork\'s own, never a person\'s.' : `What ${p.account} says, once connected.` },
    { k: 'A resource is', v: `A ${p.resource.one}, listed by ${p.resource.listedBy}. Leads give projects ${p.resource.many} one by one.` },
    { k: 'How a call names one', v: (p.resource.namedBy.length
      ? `By ${list(p.resource.namedBy)}${p.resource.patterns ? ', including identifiers that carry it' : ''}, matched by ${list(p.resource.matchedBy)}.`
      : `It doesn't say: CoWork can't tell which ${p.resource.one} a call is about, so writes are refused.`)
      + (p.resource.lookups ?? []).map(l => ` A call that names ${list(l.arguments)} is placed by asking ${l.tool} first (its ${l.read}), as the company, once per task${p.resource.accountWide ? `; none there is account-wide` : ''}.`).join('') },
    { k: 'Writes', v: `A call writes unless its tool says it only reads (readOnlyHint). A tool that says nothing ${p.unknownWrites ? 'writes' : 'reads'}.` },
    { k: 'Who asked goes in', v: p.whoAsked.length ? list(p.whoAsked.map(w => `${w.tool}'s ${w.into}`)) + '.' : "Nowhere in the service: CoWork's own record says who asked." },
  ]
}
