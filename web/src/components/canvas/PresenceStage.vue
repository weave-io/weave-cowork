<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, provide, ref, watch } from 'vue'
import { memberById, store } from '@/store'
import { avatarColor } from '@/avatarColors'
import { isPhone } from '@/layout'
import { toast } from '@/toast'
import { bringEveryone, edgeOf, entryOf, followersOf, followingIn, names, othersOn, presence, reportWhere, scrollToShow, stopFollowing, type PresencePosition } from '@/presence'
import MemberAvatar from '../MemberAvatar.vue'
import { CANVAS_PRESENCE } from './bridge'

// The canvas's body, with presence around it (writing together, slice 1), for every kind. It says where this person is: the tab, and, for a
// kind whose body scrolls inside the canvas, where its window is (a kind drawn in a frame says only its tab). Others on the same canvas who are
// out of sight show as pills at the top or bottom edge (click one to go there) and as ticks in the scrollbar beside it. While following
// someone, a frame in their colour and a bar say so, and the view goes where theirs goes; your own scrolling with the wheel or a touch, a
// click, typing or Esc stops it. While this person brought everyone here, the bar says who follows them.
const props = defineProps<{ threadId: number; tab: string | null; where: (tab: string, label?: string) => string }>()
const root = ref<HTMLElement | null>(null), body = ref<HTMLElement | null>(null)
const mine = ref<PresencePosition | null>(null)
let scroller: HTMLElement | null = null

const following = computed(() => followingIn(props.threadId))
const followed = computed(() => following.value != null ? entryOf(props.threadId, following.value) : null)
const bringing = computed(() => presence.bringing === props.threadId)
const followers = computed(() => followersOf(props.threadId, store.meId).map(e => memberById(e.memberId)?.displayName.split(' ')[0] ?? 'someone'))
const name = (id: number) => memberById(id)?.displayName.split(' ')[0] ?? 'someone'

// ---- where this person is ----
const round = (x: number) => Math.round(x * 1000) / 1000
function scrollable(el: Element): el is HTMLElement {
  if (!(el instanceof HTMLElement) || el.scrollHeight <= el.clientHeight + 1) return false
  const y = getComputedStyle(el).overflowY
  return y === 'auto' || y === 'scroll'
}
/** The body's scroller: the one that last scrolled, else the first that can. */
function findScroller(): HTMLElement | null {
  if (scroller?.isConnected && body.value?.contains(scroller)) return scroller
  if (!body.value) return null
  const walker = document.createTreeWalker(body.value, NodeFilter.SHOW_ELEMENT)
  for (let n = walker.currentNode as Element | null; n; n = walker.nextNode() as Element | null) if (scrollable(n)) return (scroller = n)
  return null
}
function measure() {
  const s = findScroller()
  mine.value = s ? { scroll: round(s.scrollTop / s.scrollHeight), view: round(s.clientHeight / s.scrollHeight) } : null
}
// a kind may say more (a caret, what they're doing) and go to someone's caret itself (./bridge)
const more = ref<Record<string, unknown> | null>(null)
let goTo: ((position: Record<string, unknown>) => boolean) | null = null
type Locate = (position: Record<string, unknown>) => { edge: 'above' | 'below' | 'in'; at: number } | null
const locate = ref<Locate | null>(null)
provide(CANVAS_PRESENCE, { report(m) { more.value = m; say() }, goTo(f) { goTo = f }, locate(f) { locate.value = f } })
/** Where someone is against this person's view: their caret, if the kind can tell, else their window. */
function placeOf(p: PresencePosition | null): { edge: 'above' | 'below' | 'in' | null; at: number | null } {
  const found = p && locate.value ? locate.value(p) : null
  if (found) return found
  return { edge: edgeOf(p, mine.value), at: p?.scroll != null ? p.scroll + (p.view ?? 0) / 2 : null }
}
function say() { if (props.tab) reportWhere(props.threadId, props.tab, more.value ? { ...mine.value, ...more.value } : mine.value, following.value) }
function onScroll(e: Event) {
  if (e.target instanceof HTMLElement && scrollable(e.target) && body.value?.contains(e.target)) scroller = e.target
  measure(); say()
}
// the body's size, and what's in it (a document that loads, a page that grows), change where its window is: measured again once a frame at most
let ro: ResizeObserver | null = null, mo: MutationObserver | null = null, frame = 0
const remeasure = () => { if (!frame) frame = requestAnimationFrame(() => { frame = 0; measure(); say() }) }
onMounted(() => {
  if (!body.value) return
  if (typeof ResizeObserver !== 'undefined') { ro = new ResizeObserver(remeasure); ro.observe(body.value) }
  if (typeof MutationObserver !== 'undefined') { mo = new MutationObserver(remeasure); mo.observe(body.value, { childList: true, subtree: true }) }
})
onBeforeUnmount(() => { ro?.disconnect(); mo?.disconnect(); cancelAnimationFrame(frame) })        // leaving the canvas is the host's to say: a tab that loads unmounts this for a moment
// a new tab: its own scroller, once it has drawn (and again as it loads)
watch(() => props.tab, () => { scroller = null; mine.value = null; more.value = null; goTo = null; locate.value = null; say(); void nextTick(() => requestAnimationFrame(() => { measure(); say(); goWhereTheyAre(true) })) }, { immediate: true })
watch(following, say)

// ---- following: go where they are ----
function goWhereTheyAre(jump = false) {
  const f = followed.value
  if (!f || f.tab !== props.tab || !f.position) return
  if (goTo?.(f.position)) return
  if (f.position.scroll == null) return
  const s = findScroller()
  if (!s) { requestAnimationFrame(() => { if (findScroller()) goWhereTheyAre(jump) }); return }
  const top = scrollToShow(f.position, s.clientHeight / s.scrollHeight) * s.scrollHeight
  if (Math.abs(s.scrollTop - top) > 2) s.scrollTo({ top, behavior: jump ? 'auto' : 'smooth' })
}
watch(() => [followed.value?.tab, followed.value?.position?.scroll, followed.value?.position?.view, JSON.stringify(followed.value?.position?.cursor ?? null)] as const, () => goWhereTheyAre(), { flush: 'post' })
watch(following, (now, was) => { if (now != null && now !== was) void nextTick(() => goWhereTheyAre(true)) })

function stop(say = true) {
  const id = following.value
  if (id == null) return
  stopFollowing()
  if (say) toast(`Stopped following ${name(id)}`)
}
// any input of your own in the canvas stops following (as in Figma and Live Share); the bar and the pills are not the canvas
function onInput(e: Event) {
  if (following.value == null) return
  if (e instanceof KeyboardEvent && ['Shift', 'Control', 'Alt', 'Meta'].includes(e.key)) return
  if (e.target instanceof Element && e.target.closest('[data-presence-chrome]')) return
  stop()
}
function onKey(e: KeyboardEvent) { if (e.key === 'Escape' && following.value != null) stop() }
onMounted(() => window.addEventListener('keydown', onKey))
onBeforeUnmount(() => window.removeEventListener('keydown', onKey))
// whoever you follow closes the canvas: following stops
watch(followed, (now, was) => { if (!now && was && following.value === was.memberId) { stopFollowing(); toast(`${name(was.memberId)} closed the canvas`) } })

// ---- who's out of sight, and the ticks ----
const here = computed(() => othersOn(props.threadId, props.tab, store.meId).flatMap(e => { const m = memberById(e.memberId); return m ? [{ e, m }] : [] }))
const placed = computed(() => { void mine.value; return here.value.map(x => ({ ...x, place: placeOf(x.e.position) })) })
const above = computed(() => placed.value.filter(x => x.m.id !== following.value && x.place.edge === 'above'))
const below = computed(() => placed.value.filter(x => x.m.id !== following.value && x.place.edge === 'below'))
const ticks = computed(() => mine.value && mine.value.view! < 1 ? placed.value.filter(x => x.place.at != null)
  .map(x => ({ x, top: Math.min(96, Math.max(0, x.place.at! * 100)) })) : [])
function jump(p: PresencePosition | null) {
  if (p && goTo?.(p)) return
  const s = findScroller()
  if (s && p?.scroll != null) s.scrollTo({ top: scrollToShow(p, s.clientHeight / s.scrollHeight) * s.scrollHeight, behavior: 'smooth' })
}

// ---- the bar and the frame ----
const colour = computed(() => following.value != null ? avatarColor(following.value) : bringing.value && store.meId ? avatarColor(store.meId) : null)
const doing = computed(() => {
  const f = followed.value
  return f ? props.where(f.tab, f.position?.label) : ''
})
function stopBringing() {
  const who = followers.value
  void bringEveryone(props.threadId, false)
  toast(who.length ? `${names(who)} stopped following you` : 'Stopped bringing everyone here')
}
</script>
<template>
  <div ref="root" class="relative flex min-h-0 flex-1" data-testid="canvas-stage" :data-following="following ?? undefined" :style="colour ? { '--c': colour } : undefined"
    @wheel.passive="onInput" @touchstart.passive="onInput" @pointerdown="onInput" @keydown="onInput">
    <div ref="body" class="artifact-stage-bg min-h-0 min-w-0 flex-1 p-3" @scroll.capture.passive="onScroll"><slot /></div>
    <div v-if="colour" class="pointer-events-none absolute inset-0 z-[4] border-2 border-(--c)" aria-hidden="true" data-testid="canvas-follow-frame" />
    <div v-if="following != null && followed" data-presence-chrome class="absolute top-2 left-1/2 z-[6] flex max-w-[calc(100%-24px)] -translate-x-1/2 items-center gap-2 rounded-full bg-(--c) py-[3px] pr-1 pl-1.5 text-[12.5px] whitespace-nowrap text-white shadow-(--menu-shadow)" role="status" data-testid="canvas-followbar">
      <MemberAvatar :member="memberById(following)" size="xs" class="shadow-[0_0_0_1.5px_rgba(255,255,255,.8)]" />
      <span class="min-w-0 truncate" data-testid="canvas-followbar-text">Following {{ name(following) }} · {{ doing }}</span>
      <button type="button" class="cursor-pointer rounded-full border-0 bg-white/20 px-2.5 py-px text-[12px] font-medium text-white hover:bg-white/32" data-testid="canvas-follow-stop" @click="stop()">Stop</button>
    </div>
    <div v-else-if="bringing" data-presence-chrome class="absolute top-2 left-1/2 z-[6] flex max-w-[calc(100%-24px)] -translate-x-1/2 items-center gap-2 rounded-full bg-(--c) py-[3px] pr-1 pl-1.5 text-[12.5px] whitespace-nowrap text-white shadow-(--menu-shadow)" role="status" data-testid="canvas-bringbar">
      <MemberAvatar :member="memberById(store.meId)" size="xs" class="shadow-[0_0_0_1.5px_rgba(255,255,255,.8)]" />
      <span class="min-w-0 truncate">{{ followers.length ? `${names(followers)} ${followers.length === 1 ? 'is' : 'are'} following you` : 'Bringing everyone here…' }}</span>
      <button type="button" class="cursor-pointer rounded-full border-0 bg-white/20 px-2.5 py-px text-[12px] font-medium text-white hover:bg-white/32" data-testid="canvas-bring-stop" @click="stopBringing">Stop</button>
    </div>
    <div v-if="above.length" data-presence-chrome class="absolute top-11 left-1/2 z-[5] flex -translate-x-1/2 gap-1.5" data-testid="canvas-edge-top">
      <button v-for="x in above" :key="x.m.id" type="button" class="edgepill" :style="{ '--c': avatarColor(x.m.id) }" :data-member="x.m.id" data-testid="canvas-edge-pill" @click="jump(x.e.position)">
        <MemberAvatar :member="x.m" size="xs" />{{ x.m.kind === 'agent' ? x.m.handle : x.m.displayName.split(' ')[0] }} ↑</button>
    </div>
    <div v-if="below.length" data-presence-chrome class="absolute bottom-12 left-1/2 z-[5] flex -translate-x-1/2 gap-1.5" data-testid="canvas-edge-bottom">
      <button v-for="x in below" :key="x.m.id" type="button" class="edgepill" :style="{ '--c': avatarColor(x.m.id) }" :data-member="x.m.id" data-testid="canvas-edge-pill" @click="jump(x.e.position)">
        <MemberAvatar :member="x.m" size="xs" />{{ x.m.kind === 'agent' ? x.m.handle : x.m.displayName.split(' ')[0] }} ↓</button>
    </div>
    <div v-if="!isPhone && mine && mine.view! < 1" class="relative w-2.5 shrink-0 border-l border-border bg-[color-mix(in_srgb,var(--text)_3%,var(--panel-bg))]" aria-hidden="true" data-testid="canvas-ticks">
      <span class="absolute inset-x-0 bg-text/9" :style="{ top: `${mine.scroll! * 100}%`, height: `${mine.view! * 100}%` }" />
      <i v-for="t in ticks" :key="t.x.m.id" class="absolute inset-x-0.5 h-3 rounded-[2px] transition-[top] duration-300 ease-out" :style="{ top: `${t.top}%`, background: avatarColor(t.x.m.id) }" :data-member="t.x.m.id" data-testid="canvas-tick" />
    </div>
  </div>
</template>
<style scoped>
.edgepill { display: inline-flex; align-items: center; gap: 5px; border: 1px solid color-mix(in srgb, var(--c) 60%, var(--border)); background: var(--card-bg); color: var(--text);
  border-radius: 999px; padding: 2px 9px 2px 3px; font-size: 12px; cursor: pointer; box-shadow: var(--menu-shadow); white-space: nowrap; }
.edgepill:hover { background: color-mix(in srgb, var(--c) 14%, var(--card-bg)); }
</style>
