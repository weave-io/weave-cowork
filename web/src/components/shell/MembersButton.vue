<script setup lang="ts">
import { PanelRight } from 'lucide-vue-next'
import { membersHidden, toggleMembers } from '../../layout'

// The header's panel button (the refresh's switch 6, for CoWork): hides or shows the member list beside the page, remembered per browser.
</script>
<template>
  <button type="button" class="grid size-7 shrink-0 cursor-pointer place-items-center rounded-btn border-0 bg-transparent text-muted transition-colors hover:bg-text/6 hover:text-text"
    :class="!membersHidden && 'text-text'" :aria-pressed="!membersHidden" :aria-label="membersHidden ? 'Show members' : 'Hide members'" :title="membersHidden ? 'Show members' : 'Hide members'"
    data-testid="members-toggle" @click="toggleMembers"><PanelRight :size="16" aria-hidden="true" /></button>
</template>
