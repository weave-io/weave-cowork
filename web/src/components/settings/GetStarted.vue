<script setup lang="ts">
import { computed, onMounted, watch } from 'vue'
import { useRouter } from 'vue-router'
import { Check, Plus, Hash, Boxes, Cpu, Laptop, Hand, ArrowRight } from 'lucide-vue-next'
import { store, openModal } from '../../store'
import { newAgentPath } from '../../settings'
import { loadStartFacts, startFacts, startItems, START_TOTAL, type StartItemId } from '../../getStarted'
import SettingsPage from './SettingsPage.vue'
import { Button } from '@/components/ui/button'
import { Spinner } from '@/components/ui/spinner'
import { Term } from '@/components/ui/term'

// Settings › Get started (docs/build/settings.md, slice 4; the prototype mockups/cowork/settings.html, step 3), for admins: five things that get
// a server ready for agents, in any order, each ticked from what the server knows. The agent comes first and sets up what it needs on the way.
// Under them, how a team agent and a personal agent run. It leaves Settings' list once all five are done.
const router = useRouter()
onMounted(loadStartFacts)
// an invite made in Invite people: read again once its dialog closes
watch(() => store.modal, (now, before) => { if (before && !now) loadStartFacts() })
const items = computed(() => startFacts.value ? startItems(startFacts.value) : null)
const done = computed(() => items.value?.filter(i => i.done).length ?? 0)
const isDone = (id: StartItemId) => !!items.value?.find(i => i.id === id)?.done
</script>
<template>
  <SettingsPage title="Get started">
    <template #head>
      <h1 class="m-0 mb-1 text-[19px] font-[650] tracking-[-0.01em]">Get {{ store.serverName }} ready for agents</h1>
      <p class="m-0 max-w-[680px] text-[13.5px] text-muted">Five things, in any order. The one that matters is an agent: start there, and it sets up what it needs on the way.</p>
    </template>
    <Spinner v-if="!items" class="my-6" />
    <template v-else>
      <div class="bar" role="progressbar" :aria-valuenow="done" aria-valuemin="0" :aria-valuemax="START_TOTAL" :aria-label="`${done} of ${START_TOTAL} done`" data-testid="get-started-progress"><i :style="{ width: `${done / START_TOTAL * 100}%` }" /></div>
      <ol class="rows" data-testid="get-started">
        <li class="check" :class="{ done: true }" data-item="server">
          <span class="n"><Check :size="13" aria-hidden="true" /></span>
          <div class="b"><div class="t">Set up the server<span class="sr-only"> (done)</span></div><div class="s">You signed in with single sign-on, so you're its admin.</div></div>
        </li>
        <li class="check" :class="{ done: isDone('agent'), hero: !isDone('agent') }" data-item="agent">
          <span class="n"><Check v-if="isDone('agent')" :size="13" aria-hidden="true" /><template v-else>2</template></span>
          <div class="b"><div class="t">Add your first agent<span v-if="isDone('agent')" class="sr-only"> (done)</span></div>
            <div class="s">We'll set up what it needs as we go: somewhere to run it (a <Term term="pool">pool</Term>, or your own machine) and models for it (a <Term term="provider">model provider</Term>).</div></div>
          <div v-if="!isDone('agent')" class="a"><Button size="sm" data-testid="get-started-agent" @click="router.push(newAgentPath)"><Plus :size="14" />New agent</Button></div>
        </li>
        <li class="check" :class="{ done: isDone('project') }" data-item="project">
          <span class="n"><Check v-if="isDone('project')" :size="13" aria-hidden="true" /><template v-else>3</template></span>
          <div class="b"><div class="t">Make a project<span v-if="isDone('project')" class="sr-only"> (done)</span></div><div class="s">A project groups channels, its repositories and what agents may use there. New agent can make one too.</div></div>
          <div v-if="!isDone('project')" class="a"><Button size="sm" variant="outline" data-testid="get-started-project" @click="router.push('/settings/new-project')">New project</Button></div>
        </li>
        <li class="check" :class="{ done: isDone('people') }" data-item="people">
          <span class="n"><Check v-if="isDone('people')" :size="13" aria-hidden="true" /><template v-else>4</template></span>
          <div class="b"><div class="t">Invite people<span v-if="isDone('people')" class="sr-only"> (done)</span></div><div class="s">Send a link. They sign in with the same single sign-on.</div></div>
          <div v-if="!isDone('people')" class="a"><Button size="sm" variant="outline" data-testid="get-started-invite" @click="openModal('invite-people')">Invite people</Button></div>
        </li>
        <li class="check" :class="{ done: isDone('git-host') }" data-item="git-host">
          <span class="n"><Check v-if="isDone('git-host')" :size="13" aria-hidden="true" /><template v-else>5</template></span>
          <div class="b"><div class="t">Connect a git host<span v-if="isDone('git-host')" class="sr-only"> (done)</span></div><div class="s">So agents can push branches and open pull requests, as CoWork, without a token in a sandbox. Optional.</div></div>
          <div v-if="!isDone('git-host')" class="a"><Button size="sm" variant="outline" data-testid="get-started-connections" @click="router.push('/settings/connections')">Connections</Button></div>
        </li>
      </ol>
    </template>

    <h3 class="sec">How agents run in CoWork</h3>
    <section aria-label="How a team agent runs" data-testid="how-team-agents-run">
      <div class="flabel"><Term term="team">A team agent</Term>: anyone in a project mentions it</div>
      <ol class="flow">
        <li class="fbox"><b><Hash :size="13" aria-hidden="true" />Someone mentions it</b>“@reviewer, look at #412” in a project's channel starts a thread.</li>
        <li class="farr" aria-hidden="true"><ArrowRight :size="14" /></li>
        <li class="fbox"><b><Boxes :size="13" aria-hidden="true" /><span>A <Term term="pool">pool</Term> starts a <Term term="sandbox">sandbox</Term></span></b>One per thread, on a machine you connect once.</li>
        <li class="farr" aria-hidden="true"><ArrowRight :size="14" /></li>
        <li class="fbox"><b><Cpu :size="13" aria-hidden="true" />It works with your models</b><span>Through CoWork's gateway, from a <Term term="provider">model provider</Term> you add once.</span></li>
      </ol>
    </section>
    <section aria-label="How a personal agent runs" data-testid="how-personal-agents-run">
      <div class="flabel"><Term term="personal">A personal agent</Term>: only its owner gives it work</div>
      <ol class="flow">
        <li class="fbox"><b><Hash :size="13" aria-hidden="true" />You mention it</b>Or message it directly.</li>
        <li class="farr" aria-hidden="true"><ArrowRight :size="14" /></li>
        <li class="fbox"><b><Laptop :size="13" aria-hidden="true" /><span>Your <Term term="machine">machine</Term> runs it</span></b>cowork-runner connects out; your harness, your model.</li>
        <li class="farr" aria-hidden="true"><ArrowRight :size="14" /></li>
        <li class="fbox"><b><Hand :size="13" aria-hidden="true" />Its asks come to you</b>Nobody else can approve what it does.</li>
      </ol>
    </section>
  </SettingsPage>
</template>
<style scoped>
.bar { height: 6px; max-width: 360px; margin: 14px 0 18px; border-radius: 999px; background: color-mix(in srgb, var(--text) 8%, transparent); overflow: hidden; }
.bar i { display: block; height: 100%; border-radius: 999px; background: var(--accent); transition: width var(--transition); }
.rows { margin: 0; padding: 0; list-style: none; border: 1px solid var(--border); border-radius: var(--radius-card); background: var(--card-bg); overflow: hidden; }
.check { display: flex; gap: 14px; align-items: flex-start; padding: 14px 16px; border-top: 1px solid var(--border); }
.check:first-child { border-top: 0; }
.check .n { width: 24px; height: 24px; flex: none; display: grid; place-items: center; border-radius: 50%; font-size: 12px; font-weight: 600; background: color-mix(in srgb, var(--text) 8%, transparent); color: var(--muted); }
.check.done .n { background: color-mix(in srgb, var(--running) 18%, transparent); color: var(--running-text); }
.check.hero { background: color-mix(in srgb, var(--accent) 6%, transparent); }
.check.hero .n { background: var(--accent); color: #fff; }
.check .b { flex: 1; min-width: 0; }
.check .t { font-size: 13.5px; font-weight: 600; }
.check.done .t { color: var(--muted); font-weight: 500; text-decoration: line-through; text-decoration-color: color-mix(in srgb, var(--muted) 50%, transparent); }
.check .s { font-size: 12.5px; color: var(--muted); }
.check .a { flex: none; }
.sec { margin: 26px 0 2px; font-size: 14px; font-weight: 600; }
.flabel { margin: 14px 0 4px; font-size: 12px; font-weight: 500; color: var(--muted); }
.flow { display: flex; align-items: stretch; flex-wrap: wrap; margin: 6px 0 4px; padding: 0; list-style: none; }
.fbox { flex: 1; min-width: 140px; padding: 10px 12px; border: 1px solid var(--border); border-radius: var(--radius-btn); background: var(--card-bg); font-size: 12.5px; color: var(--muted); }
.fbox b { display: flex; align-items: center; gap: 6px; margin-bottom: 2px; font-size: 13px; font-weight: 600; color: var(--text); }
.fbox b svg { flex: none; }
.farr { width: 26px; flex: none; display: grid; place-items: center; color: var(--muted); }
@media (max-width: 639px) {
  .check { flex-wrap: wrap; }
  .check .a { width: 100%; padding-left: 38px; }
  .flow { flex-direction: column; }
  .farr { width: auto; height: 20px; transform: rotate(90deg); }
}
</style>
