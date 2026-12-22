// The built-in Artifact canvas kind (the server's ArtifactCanvas): what an agent showed with cowork_show, in versions. Its tab is the
// artifact's title and its viewer's chip; its body is ArtifactView; its own buttons are Download and Redact; the ask box quotes the version.
import { Download, Trash2 } from 'lucide-vue-next'
import { artifactById, canvasLink, loadArtifact, pickVersion, shownVersion } from '@/artifacts'
import { memberById } from '@/store'
import { post } from '@/api'
import { confirmAction } from '@/components/ui/confirm/confirm-action'
import ArtifactView from '@/components/artifacts/ArtifactView.vue'
import { viewerOf, type CanvasAction, type CanvasKindDeclaration } from './registry'

const at = (ms: number) => new Date(ms).toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' })

export const artifactKind: CanvasKindDeclaration = {
  id: 'artifact',
  label: 'Artifact',
  drawn: 'built-in',

  tab(tab) {
    const a = artifactById(tab.id)
    return { title: a?.title ?? '…', chip: viewerOf(a?.kind ?? 'file', a?.viewer).chip }
  },

  view(tab, place) {
    const a = artifactById(tab.id), v = shownVersion(a, tab)
    if (!a || !v) return null
    const agent = memberById(a.agentId)?.displayName ?? 'the agent'
    const actions: CanvasAction[] = []
    if (!v.redacted) actions.push({ testid: 'canvas-download', label: 'Download', icon: Download, href: `/api/artifacts/${a.id}/versions/${v.version}/download` })
    if (a.canRedact && !v.redacted) actions.push({
      testid: 'canvas-redact', label: 'Redact this version', icon: Trash2,
      run: () => confirmAction({
        title: 'Redact this version?', subject: `${v.title} · v${v.version}`, body: 'Its files are deleted for everyone. The card and the audit keep the fact that it was shown.',
        confirmLabel: 'Redact version', destructive: true, run: async () => { await post(`/artifacts/${a.id}/redact`, { version: v.version }); await loadArtifact(a.id, true) },
      }),
    })
    return {
      title: v.title,
      by: memberById(v.publishedBy)?.displayName ?? agent,
      agent,
      madeBy: a.agentId,
      version: v.version,
      versions: a.versions.map(x => ({ version: x.version, label: `v${x.version} · ${at(x.at)}${x.redacted ? ' · redacted' : ''}`, mark: 'plain' as const })),
      body: ArtifactView,
      props: { artifact: a, version: v },
      link: canvasLink(place.origin, place.channelId, place.threadId, a.id, tab.version),
      page: { path: `/artifacts/${a.id}`, query: tab.version != null ? { v: String(v.version) } : {} },
      actions,
      quote: { artifactId: a.id, version: v.version },
    }
  },

  load(tab) { void loadArtifact(tab.id) },

  /** the latest version that wasn't redacted means "follow the latest" */
  pickVersion(tab, version) {
    pickVersion(tab.id, version === artifactById(tab.id)?.versions.find(x => !x.redacted)?.version ? null : version, 'artifact')
  },
}
