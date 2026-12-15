// What a connection package declares, as the server reads it from connection.json (ConnectionPackagesApi), and the sentences the install sheet
// shows for it (mockups/cowork/connection-packages.html, step 1: Reaches, Connects as, A resource is, How a call names one, Writes, Who asked
// goes in). Nothing here names a service: every word comes from the package.
export interface PackageDeclares {
  id: string; version: string; title: string; publisher: string | null; summary: string | null; icon: string | null; shipsWithCoWork: boolean
  reaches: string[]
  connects: { authorize: string; scopes: string; extras: string[] }
  resource: { one: string; many: string; listedBy: string; matchedBy: string[]; namedBy: string[]; patterns: boolean }
  account: string
  unknownWrites: boolean
  whoAsked: { tool: string; into: string }[]
  words: number
}

const list = (xs: string[]) => xs.length <= 1 ? xs.join('') : `${xs.slice(0, -1).join(', ')} and ${xs[xs.length - 1]}`

/** The install sheet's rows for what a package declares. */
export function packageRows(p: PackageDeclares): { k: string; v: string }[] {
  return [
    { k: 'Reaches', v: `Its hosted MCP server at ${list(p.reaches)}. Nothing of the package runs on this server.` },
    { k: 'Connects as', v: `The company, by OAuth on ${p.connects.authorize}${p.connects.scopes ? `, asking for ${p.connects.scopes}` : ''}${p.connects.extras.length ? ` (${p.connects.extras.join(', ')})` : ''}. CoWork keeps the token, encrypted. Never a person's login.` },
    { k: 'Its account', v: `What ${p.account} says, once connected.` },
    { k: 'A resource is', v: `A ${p.resource.one}, listed by ${p.resource.listedBy}. Leads give projects ${p.resource.many} one by one.` },
    { k: 'How a call names one', v: p.resource.namedBy.length
      ? `By ${list(p.resource.namedBy)}${p.resource.patterns ? ', including identifiers that carry it' : ''}, matched by ${list(p.resource.matchedBy)}.`
      : `It doesn't say: CoWork can't tell which ${p.resource.one} a call is about, so writes are refused.` },
    { k: 'Writes', v: `A call writes unless its tool says it only reads (readOnlyHint). A tool that says nothing ${p.unknownWrites ? 'writes' : 'reads'}.` },
    { k: 'Who asked goes in', v: p.whoAsked.length ? list(p.whoAsked.map(w => `${w.tool}'s ${w.into}`)) + '.' : "Nowhere in the service: CoWork's own record says who asked." },
  ]
}
