// Model providers and harness profiles, as Settings › Models and the team agent dialog show them (docs/build/model-providers.md).
// A provider speaks gateway APIs (Anthropic's messages API, OpenAI's chat API); a harness speaks some of them. No translation between the two:
// a provider that speaks none of a harness's APIs is shown, greyed, with the reason.

export type GatewayApi = 'anthropic-messages' | 'openai-chat'

export interface ModelProvider {
  id: number; kind: string; kindLabel: string; name: string; baseUrl: string; apis: GatewayApi[]
  hasKey: boolean; keyUnreadable: boolean; keyEnding: string | null
  checkedAt: number | null; works: boolean | null; checkError: string | null; models: string[]; usedBy: number
  copilotSignedIn: boolean | null; fromBefore: boolean
  /** a kind that reads a sign-in on the server's machine: whose account it was, and its plan, at its last check */
  account?: string | null; plan?: string | null
}
export interface ProviderKind { id: string; label: string; apis: GatewayApi[]; needsAddress: boolean; needsKey: boolean; keyRequired: boolean }
export interface HarnessProfile { id: string; label: string; image: string; apis: GatewayApi[]; ownImage: boolean }
export interface ProviderCheck { works: boolean; error: string | null; models: string[]; model: string | null; account?: string | null; plan?: string | null }
/** Whose sign-in the server's machine has, for a kind that reads one (your Copilot plan): never the token. */
export interface MachineSignIn { signedIn: boolean; login: string | null; plan: string | null }

/** The kind that reads the GitHub Copilot sign-in OpenCode keeps on the server's machine (stored as `github-copilot`). */
export const copilotKind = 'github-copilot'
export const isCopilot = (p: { kind: string }) => p.kind === copilotKind
/** "alex-lumen's own plan"; "One person's own plan" before a check said whose ("one person's…" inside a sentence). */
export const ownPlan = (login: string | null | undefined, inSentence = false) => login ? `${login}'s own plan` : `${inSentence ? 'o' : 'O'}ne person's own plan`

/** What each kind is, in the add screens. */
export const kindHints: Record<string, string> = {
  anthropic: 'An API key from the Anthropic Console.',
  openai: 'An API key from the OpenAI platform.',
  'anthropic-compatible': "Any service that speaks Anthropic's messages API: your own gateway or proxy, a cloud's model service.",
  'openai-compatible': "Any service that speaks OpenAI's chat API: OpenRouter, a model on your own machine.",
  [copilotKind]: "The GitHub Copilot sign-in OpenCode keeps on the server's machine. No key to paste.",
}
/** Offered to admins however many people the server has (decided 17 December 2026, 1A), saying whose plan it is. */
export const addableKinds = ['anthropic', 'openai', 'anthropic-compatible', 'openai-compatible', copilotKind]

/** What a harness profile says in the dialog. */
export const profileHints: Record<string, string> = {
  'opencode-2.4.1': 'Any model provider.',
  'claude-code': "Providers that speak Anthropic's API.",
  'own-image': 'A harness command and an image you built, as before.',
}

const apiName = (api: GatewayApi) => api === 'anthropic-messages' ? "Anthropic's" : "OpenAI's"
/** "Anthropic's messages API", "OpenAI's chat API" */
export const apiLabel = (api: GatewayApi) => api === 'anthropic-messages' ? "Anthropic's messages API" : "OpenAI's chat API"

/** The harness's name without its version, as the list says it: "Claude Code 2.1.341" → "Claude Code". */
export const harnessName = (p: HarnessProfile) => p.label.replace(/\s+\d[\d.]*$/, '')

/** Whether a harness can use a provider: they share an API. */
export const fits = (profile: HarnessProfile, provider: { apis: GatewayApi[] }) => profile.apis.some(a => provider.apis.includes(a))

/** Why a provider can't be picked for a harness ("only OpenAI's API"), or null when it can. */
export function whyNot(profile: HarnessProfile, provider: { apis: GatewayApi[] }): string | null {
  if (fits(profile, provider)) return null
  return provider.apis.length === 1 ? `only ${apiName(provider.apis[0]!)} API` : 'not its API'
}

/** The built-in harnesses a provider works with ("Claude Code", "OpenCode"), and the ones it doesn't, with why. */
export function worksWith(provider: { apis: GatewayApi[] }, profiles: HarnessProfile[]) {
  const builtIn = profiles.filter(p => !p.ownImage)
  const yes = builtIn.filter(p => fits(p, provider)).map(harnessName).sort((a, b) => a.localeCompare(b))
  const no = builtIn.filter(p => !fits(p, provider)).map(p => `not ${harnessName(p)}: speaks only ${apiLabel(provider.apis[0]!)}`)
  return { yes, no }
}

/** "checked 2 min ago", "not checked yet". */
export function checkedAgo(at: number | null, now = Date.now()): string {
  if (at == null) return 'not checked yet'
  const s = Math.max(0, Math.round((now - at) / 1000))
  if (s < 60) return 'checked just now'
  if (s < 3600) return `checked ${Math.round(s / 60)} min ago`
  if (s < 86400) return `checked ${Math.round(s / 3600)} h ago`
  return `checked ${Math.round(s / 86400)} d ago`
}

/** What the check found, in a sentence: "Asked for its models and sent one short message to claude-haiku-4-5. It speaks Anthropic's messages
 *  API, so Claude Code and OpenCode can use it." */
export function checkSentence(check: ProviderCheck, apis: GatewayApi[], profiles: HarnessProfile[]): string {
  const who = worksWith({ apis }, profiles).yes
  const api = apis.length ? apiLabel(apis[0]!) : 'its API'
  const cant = profiles.filter(p => !p.ownImage && !fits(p, { apis }))
    .map(p => ` ${harnessName(p)} can't (it speaks ${p.apis.length === 1 ? `${apiName(p.apis[0]!)} API` : 'other APIs'}).`).join('')
  return `Asked for its models and sent one short message to ${check.model}. It speaks ${api}, so ${who.join(' and ') || 'no built-in harness'} can use it.${cant}`
}
