<script setup lang="ts">
import { Check, TriangleAlert, User } from 'lucide-vue-next'
import { Spinner } from '@/components/ui/spinner'
import type { MachineSignIn } from '../../modelProviders'

// Your Copilot plan, on this machine (decided 17 December 2026): before it's added, whose GitHub Copilot sign-in the server's machine has, and
// that every team agent on it spends that person's plan; or, when the machine isn't signed in, how to sign it in. Never the token.
defineProps<{ signIn: MachineSignIn | null; loading: boolean }>()
</script>
<template>
  <div v-if="loading && !signIn" class="signin" data-testid="machine-sign-in-loading"><Spinner size="xs" /><span>Looking for the server's machine's GitHub Copilot sign-in…</span></div>
  <template v-else-if="signIn?.signedIn">
    <div class="signin ok" data-testid="machine-signed-in">
      <Check :size="15" aria-hidden="true" />
      <span>The server's machine is signed in to GitHub Copilot<template v-if="signIn.login"> as <b>{{ signIn.login }}</b></template><template v-if="signIn.plan"> ({{ signIn.plan }})</template>.
        <span class="m">Read from OpenCode's sign-in there. CoWork keeps it on the server and never sends it to a sandbox.</span></span>
    </div>
    <div class="whose" data-testid="whose-plan">
      <User :size="15" aria-hidden="true" />
      <span v-if="signIn.login">This is <b>{{ signIn.login }}'s own plan</b>. Every team agent that uses it, whoever gives it work, spends {{ signIn.login }}'s Copilot requests. GitHub's terms say one login is for one person, so this is meant for a server you use alone. CoWork connecting as the company, through a GitHub App, comes later.</span>
      <span v-else>This is <b>one person's own plan</b>. Every team agent that uses it, whoever gives it work, spends that person's Copilot requests. GitHub's terms say one login is for one person, so this is meant for a server you use alone. CoWork connecting as the company, through a GitHub App, comes later.</span>
    </div>
  </template>
  <div v-else-if="signIn" class="signin no" data-testid="machine-not-signed-in">
    <TriangleAlert :size="15" aria-hidden="true" />
    <span><b class="font-semibold">The server's machine isn't signed in to GitHub Copilot.</b>
      <span class="m">There, as the user CoWork runs as, run <code>opencode auth login</code> and pick GitHub Copilot, then Check again. CoWork reads that sign-in; it never asks for your GitHub password or token.</span></span>
  </div>
</template>
<style scoped>
.signin { display: flex; gap: 9px; align-items: flex-start; padding: 9px 11px; border-radius: var(--radius-btn); font-size: 13px; margin: 0 0 10px; color: var(--muted); }
.signin > svg { flex: none; margin-top: 2px; }
.signin.ok { color: var(--text); background: color-mix(in srgb, var(--running) 9%, transparent); }
.signin.ok > svg { color: var(--running-text); }
.signin.no { color: var(--text); background: color-mix(in srgb, var(--idle) 9%, transparent); }
.signin.no > svg { color: var(--idle-text); }
.signin b { font-weight: 600; }
.signin .m { color: var(--muted); font-size: 12.5px; display: block; margin-top: 2px; }
.signin code { font-family: var(--mono); font-size: 12px; background: color-mix(in srgb, var(--text) 8%, transparent); border-radius: 4px; padding: 0 4px; color: var(--text); }
.whose { display: flex; gap: 9px; align-items: flex-start; padding: 9px 11px; border-radius: var(--radius-btn); font-size: 12.5px; color: var(--muted);
  border: 1px solid color-mix(in srgb, var(--idle) 35%, var(--border)); margin: 0 0 10px; }
.whose > svg { flex: none; color: var(--idle-text); margin-top: 2px; }
.whose b { color: var(--text); font-weight: 500; }
</style>
