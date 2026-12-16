<script setup lang="ts">
import { computed, onMounted, watch, type Component } from 'vue'
import { useRouter } from 'vue-router'
import { ArrowLeft, Sparkles, Bot, Boxes, Cpu, User, Folder, Plus, Users, Hexagon, Link2, Shapes, SlidersHorizontal, Smile, ArrowUp, ScrollText, Brain } from 'lucide-vue-next'
import { store } from '../../store'
import { settingsGroups, type SettingsItem, type SettingsPlace } from '../../settings'
import { loadStartFacts, startProgress } from '../../getStarted'
import { agentsYouSee, inYourProjects, loadAgentsInYourProjects } from '../../agentsYouSee'
import { leaveSettings } from './leave'

// Settings' own list, in place of the channel list (the prototype, mockups/cowork/settings.html): "Settings" and "← <server name>" back to
// where you were, then the sections grouped by what you're setting up. On a phone it fills the screen and a section opens over it.
const props = defineProps<{ place: SettingsPlace }>()
const router = useRouter()
const icons: Record<SettingsItem['id'], Component> = {
  'get-started': Sparkles, profile: User, agents: Bot, 'where-agents-run': Boxes, models: Cpu, project: Folder, 'new-project': Plus, people: Users, services: Hexagon,
  connections: Link2, 'canvas-packages': Shapes, general: SlidersHorizontal, emoji: Smile, updates: ArrowUp, audit: ScrollText, memory: Brain,
}
const groups = computed(() => settingsGroups({
  isAdmin: store.isAdmin,
  projects: store.projects,
  agents: agentsYouSee(store.members, { meId: store.meId, isAdmin: store.isAdmin, inYourProjects: inYourProjects.value }).length,
  people: store.members.filter(m => m.kind === 'person' && !m.removed).length,
  poolOffline: (store.pools?.offline.length ?? 0) > 0,
  updatesFailing: store.updates != null,
  started: startProgress.value,
}))
// what Get started and the agents in your projects need beyond the bootstrap, read when Settings opens and again when the server says something changed
const load = () => { loadStartFacts(); loadAgentsInYourProjects() }
onMounted(load)
watch(() => [store.viewsVersion, store.projects.map(p => p.id).join(), store.isAdmin], load)
// an agent's page is under Agents
const on = (i: SettingsItem) => i.id === 'project' ? props.place.section === 'project' && props.place.projectId === i.projectId
  : i.id === 'agents' ? props.place.section === 'agents' || props.place.section === 'agent' || props.place.section === 'new-agent' : props.place.section === i.id
</script>
<template>
  <nav class="thin-scrollbar flex min-h-0 min-w-0 flex-1 flex-col overflow-auto px-2 pb-4" aria-label="Settings" data-testid="settings-nav">
    <div class="flex h-12 shrink-0 items-center gap-2 px-1.5">
      <span class="text-[15px] font-semibold">Settings</span>
      <button type="button" class="back" data-testid="settings-back" :title="`Back to ${store.serverName}`" @click="leaveSettings(router)"><ArrowLeft :size="14" aria-hidden="true" /><span class="truncate">{{ store.serverName }}</span></button>
    </div>
    <div v-for="g in groups" :key="g.label" class="mt-3" :data-settings-group="g.label">
      <h4 v-if="g.label" class="m-0 mb-0.5 px-2.5 text-[12.5px] font-medium text-muted">{{ g.label }}</h4>
      <button v-for="i in g.items" :key="i.path" type="button" class="ni" :class="{ on: on(i), act: i.action }" :aria-current="on(i) ? 'page' : undefined"
        :data-section="i.id === 'project' ? `project-${i.projectId}` : i.id" @click="router.push(i.path)">
        <component :is="icons[i.id]" :size="15" class="shrink-0" aria-hidden="true" />
        <span class="truncate">{{ i.label }}</span>
        <span v-if="i.progress" class="r"><span class="prog" data-testid="get-started-count">{{ i.progress }}</span></span>
        <span v-else-if="i.count != null || i.note || i.dot" class="r">
          <template v-if="i.count != null">{{ i.count }}</template><template v-else-if="i.note">{{ i.note }}</template>
          <span v-if="i.dot" class="size-2 rounded-full bg-idle" role="img" :aria-label="i.dot" :title="i.dot" :data-testid="`settings-${i.id}-dot`" />
        </span>
      </button>
    </div>
  </nav>
</template>
<style scoped>
/* the channel list's rows (session list B): one weight, the open row a neutral tint */
.ni { width: 100%; min-width: 0; min-height: 32px; display: flex; align-items: center; gap: 9px; padding: 0 10px; margin: 1px 0; border: 0; border-radius: var(--radius-btn); background: transparent; color: var(--muted); text-align: left; cursor: pointer; font-size: 13px; line-height: 20px; transition: background var(--transition), color var(--transition); }
.ni:hover { background: color-mix(in srgb, var(--text) 5%, transparent); color: var(--text); }
.ni.on { background: color-mix(in srgb, var(--text) 8%, transparent); color: var(--text); font-weight: 500; }
.ni.act, .ni.act svg { color: var(--accent-text); }
.ni .r { margin-left: auto; display: flex; align-items: center; gap: 6px; font-size: 12px; font-weight: 400; color: var(--muted); }
.ni .prog { padding: 1px 7px; border-radius: 999px; background: var(--accent-dim); color: var(--accent-text); font-size: 11.5px; font-weight: 500; }
.ni[data-section=get-started] { color: var(--text); }
.back { margin-left: auto; display: inline-flex; min-width: 0; align-items: center; gap: 6px; height: 28px; padding: 0 10px; border: 0; border-radius: var(--radius-btn); background: transparent; color: var(--muted); font-size: 12.5px; font-weight: 500; cursor: pointer; transition: background var(--transition), color var(--transition); }
.back:hover { background: color-mix(in srgb, var(--text) 6%, transparent); color: var(--text); }
@media (max-width: 767px) { .ni { min-height: 38px; } }
</style>
