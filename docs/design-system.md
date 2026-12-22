# CoWork's design system

How CoWork looks, written down after the refresh (#49–#55, December 2026), which brought Weave Fleet's Copilot-app look
to CoWork: a flat page, one-line headers, a slim composer, the live line, session list B and a member list you can hide.
Read this before changing a screen, and change it in the same PR when you change a token or a shared part.

- **Where it lives:** the tokens in [`web/src/assets/main.css`](../web/src/assets/main.css) (CoWork's copy of Fleet's),
  CoWork's own rules in [`web/src/app.css`](../web/src/app.css), the themes in [`web/src/theme.ts`](../web/src/theme.ts),
  the shared parts in [`web/src/components/ui/`](../web/src/components/ui/).
- **What it was agreed from:** the refresh's mockup, [`mockups/cowork/refresh/index.html`](../mockups/cowork/refresh/index.html),
  and the screenshots under `docs/screens/refresh-*/` (before and after, dark and light).
- **Not this:** [`cowork-design`](../src/CoWork.Contracts/Skills/cowork-design/SKILL.md) is the guide for the pages
  *agents* make and show in the canvas. Those pick their own look; the app itself follows this document.

## The idea in one paragraph

CoWork is a quiet room where the conversation is the thing you look at. Surfaces differ by tone and one hairline, never
by boxes inside boxes. Text is one family at a few sizes, mostly 13–14px. Colour is kept for what means something: the
accent for what you can act on and what's yours, the status colours for work (working, waiting, done, lost). Everything
else is `--text` or `--muted`. Something only becomes a card when it changes what you can do (an ask, an outcome, a
sandbox that can't come back). Motion says "alive" and nothing more, and stops under reduced motion.

## Colour

### Surfaces

Three surfaces, from the window out:

| Token | Dark | Light | Used for |
|---|---|---|---|
| `--main-bg` (and `--rail-bg`) | `#0d0d10` | `#F3F2EF` | The window: the rail and the channel list sit straight on it. |
| `--panel-bg` | `#141418` | `#FFFFFF` | The page: channel, thread, search, project settings, member list, dialogs. |
| `--card-bg` | `#1b1b20` | `#FFFFFF` | Raised things on the page: the composer, menus, tooltips, cards, inputs. |

The page is set apart from the sidebar by its tone and a single `border-l border-border`: no gutter, no rounded card
around it (the refresh's "flat page"). In light themes the step from `--main-bg` to white does the work; in dark ones it's
the step from `#0d0d10` to `#141418`.

### Lines

| Token | Dark | Light | Used for |
|---|---|---|---|
| `--border` | `rgba(255,255,255,.075)` | `rgba(26,25,24,.09)` | Every hairline: headers, panels, cards. Translucent, so it reads the same on every surface. Set on `*` in the base layer. |
| `--border-strong` | `rgba(255,255,255,.14)` | `rgba(26,25,24,.2)` | What you type into or press: the composer's resting border. |
| `--color-input` (Tailwind `border-input`) | 18% of `--text` | 18% of `--text` | Field borders and the switch's off track. |

### Text

| Token | Dark | Light | Used for |
|---|---|---|---|
| `--text` | `#e8e8ec` | `#1A1918` | Names, titles, message bodies, anything you read first. |
| `--muted` | `#8e8e9a` | `#67645F` | Times, handles, labels, meta lines, icons at rest, read channels. |

Both reach 4.5:1 on every surface in every theme.

### Accent

| Token | Dark | Light | Used for |
|---|---|---|---|
| `--accent` / `--primary` | `#6365f1` | `#5B6EC7` | Fills, borders, icons, the focus ring, the primary button. |
| `--accent-text` | `#8284F4` | `#4D5EA9` | Accent *words*: links, mentions, "3 replies", "Invite an agent", "New project". |
| `--accent-dim` | 15% accent | 12% accent | Tints: mentions, the Agent badge, kind chips, inline `code`, a post opened from search. |
| `--primary-foreground` | `#ffffff` | `#ffffff` | Words and icons on a solid accent fill. |

### Status

Each status has a colour for dots, glyphs, rings and tints (3:1) and a `-text` twin for words (4.5:1, on every surface
and on its own tint). **Words always use the `-text` token**; the plain one is for shapes.

| Meaning in CoWork | Colour | Words | Dark / light |
|---|---|---|---|
| Working, online, done a step (✓) | `--running` | `--running-text` | `#22c55e` / `#16A149` |
| Waiting for someone, a pool offline, asks | `--idle` | `--idle-text` | `#f59e0b` / `#D27306` |
| Done, unread replies (blue dot) | `--complete` | `--complete-text` | `#3b82f6` / `#2563eb` |
| Starting | `--queued` | `--queued-text` | `#8b5cf6` / `#7c3aed` |
| Failed, lost, errors | `--error` | `--error-text` | `#ef4444` / `#dc2626` |
| Destructive buttons and menu rows | `--destructive` | `--error-text` | `#dc2626` |

Tints of a status colour are made with `color-mix(in srgb, var(--running) 14%, transparent)` (13–20% depending on the
hue; see `.status-pill`). `--coral` / `--coral-text` and the `--pr-*`, `--check-*`, `--diff-*` and `--row-*` tokens come
with Fleet's file; CoWork doesn't use them yet.

### Neutral tints for interaction

Hover, open and selected states are a little `--text` over whatever is underneath, so they work on every surface and in
every theme. In Tailwind: `bg-text/5`.

| State | Tint | Where |
|---|---|---|
| A post under the pointer | `text/4` | `PostItem` |
| A row under the pointer | `text/5` | sidebar rows, the thread line under a post, the server and user menus |
| A toolbar button under the pointer, or its menu open | `text/6` | header buttons, the panel button, ⋯ |
| A highlighted menu row | `text/7` | every menu and the @-mention list |
| The open row | `text/8` | the channel or thread you're in |
| The active rail button | `text/9` | the server button on the rail |

### Avatars

A member's colour is picked by their id from eight fills in [`avatarColors.ts`](../web/src/avatarColors.ts)
(`#4F46E5 #0F766E #C2410C #BE185D #1D4ED8 #7E22CE #4D7C0F #B91C1C`). The fill is the same in every theme and each one
holds white initials at 4.5:1. **A person is a circle, an agent a rounded square**, so you can tell them apart without
colour. A **service** (a CI job, not a member) is a **hexagon** in one slate for every service (`serviceAvatarColor`,
`#475569`), with its acronym ("CI") when its name ends in one. An **automation** (not a member either) is a bolt (`Zap`) on
`--accent`, in an agent's rounded square. An agent's avatar can carry an 11px status dot (`--running` online, 60% `--muted` offline) ringed in
`--panel-bg`.

### Code

Syntax colours are `--code-key`, `--code-str`, `--code-num`, `--code-com`, `--code-fn`, `--code-type`, `--code-tag`
in `app.css`, with a darker set for the two light themes.

### A whiteboard

A whiteboard draws with its own tokens in `app.css`: `--board` (the board, a little off `--main-bg`) with a dot grid in
`--board-dot`, `--board-ink` for pen strokes and arrows, `--shape-fill` and `--shape-line` for shapes, `--section-fill`
and `--section-line` for sections, and four sticky colours, `--sticky-yellow`, `--sticky-pink`, `--sticky-green` and
`--sticky-lilac`, always with `--sticky-ink` text (paler stickies and a `--card-bg` shape fill in the two light themes).

## Themes

Ten themes, the same ids and names as Fleet's, plus **System** (follows the operating system, resolves to Default dark or
Light). The choice is kept per browser under `weave:theme`.

| Theme | Scheme | | Theme | Scheme |
|---|---|---|---|---|
| Default dark (`dark`) | dark | | Dracula | dark |
| Light | light | | Solarized Dark | dark |
| Weave Classic | dark | | Solarized Light | light |
| Black (OLED) | dark | | Monokai | dark |
| Nord | dark | | GitHub Dark | dark |

- A theme is a block of the same variables under `:root[data-theme="…"]`; `theme.ts` sets `data-theme` and
  `color-scheme` on `<html>`.
- Tailwind's `dark:` follows the theme, not the OS: every theme counts as dark except `light` and `solarized-light`.
  A new light theme goes in that `@custom-variant dark` list in `main.css`.
- **Never write a colour in a component.** Use a token (`var(--…)` or its Tailwind name), so all ten themes keep working.
  The exceptions are avatar fills and agents' own pages in the canvas.
- [`theme-contrast.test.ts`](../web/src/theme-contrast.test.ts) checks every text token on every surface at 4.5:1 in
  every theme, and the avatar fills against white. A new text or surface token belongs in that test.

## Type

- **Inter Variable** for everything, **JetBrains Mono Variable** for code, branches, commands, file paths and tool calls
  (`font-mono`). Both are bundled (`@fontsource-variable/*`); nothing loads from the internet.
- The base is **14px, line-height 1.5**. Text sizes are set in pixels, on a short scale:

| Size | Weight | Used for |
|---|---|---|
| 24 / 19 / 16px | 650 | Headings in a markdown document in the canvas (`.doc`, 14.5px body, 1.6 line-height) |
| 17 / 16 / 14.5px | 650 | Headings inside a post (`.body`): modest, so a post doesn't shout |
| 16px | 600 | Dialog titles, empty-state titles |
| 15px | 600 | The server's name at the top of the channel list |
| 14px | 500 | Header titles (`#checkout-app`, a thread's title); message bodies at 400 |
| 13.5px | 600 | A post's author |
| 13px | 400–500 | The workhorse: sidebar rows, menu rows, the thread line, tool rows, card text, member names |
| 12.5px | 400–500 | Secondary lines: section labels ("Channels", "People — 4"), the line under the composer, meta |
| 12px | 400 | Times, handles, mono inside rows, tooltips (`text-xs`) |
| 11–11.5px | 500–600 | Status pills, menu labels, key chips |
| 10–10.5px | 600–700 | The `AGENT` badge and artifact kind chips (uppercase, letter-spaced) |

- **Weights:** 400 to read, 500 to mark (the open row, an unread channel, titles), 600 for names and dialog titles, 700
  only in tiny uppercase chips. No bold paragraphs.
- **Uppercase** only for tiny chips (`AGENT`, `HTML`, `MD`), menu group labels and an ask card's "Researcher asks".
  Section labels in lists are sentence case since the refresh.
- Figures that tick (seconds on the live line) use `tabular-nums`.

## Shape, space and size

### Radii

| Token | Value | Tailwind | Used for |
|---|---|---|---|
| `--radius-btn` | 8px | `rounded-btn` | Buttons, rows, inputs, tooltips, an agent's avatar |
| `--radius-card` | 10px | `rounded-card` | Cards, menus, the @-mention list, the voice bar |
| `--radius-panel` | 12px | `rounded-panel` | Dialogs |
| `--radius-composer` | 14px | `rounded-composer` | The composer |
| — | 999px | `rounded-full` | Status pills, the send button, the artifacts chip, a person's avatar, dots |

Small inline things (the thread line, tool rows, the agent badge, `code`) use 4–6px.

### The shell

```
┌──────┬────────────────┬──────────────────────────────────────────┬─────────────┐
│ rail │ channel list   │ header (48px, one line, border-b)        │ member list │
│ 48px │ 244px          ├──────────────────────────────────────────┤ 244px       │
│      │ on --main-bg   │ feed or thread on --panel-bg             │ 180–420px,  │
│      │                │                                          │ resizable,  │
│      │                │ composer (44px pill)                     │ hideable    │
│      │                │ quiet line under it                      │             │
└──────┴────────────────┴──────────────────────────────────────────┴─────────────┘
```

| Part | Size |
|---|---|
| Rail | 48px wide; 40px buttons, 18px icons; the logo at 32px |
| Channel list | 244px; rows at least 32px high (38px on a phone), 10px side padding |
| Headers | 48px (`h-12`), one line, `px-3 sm:px-4`, `border-b` |
| A thread's quick look beside the channel | 400px by default, at least 320px |
| Member list | 244px (220px beside a quick look), 180–420px |
| Canvas beside a thread | 48% of the room, 420–860px, at least 320px |
| Whatever is beside a panel | never narrower than 360px |
| A post | `grid-cols-[32px_1fr]`, 12px gap, `px-2.5 py-1.5`; cards and tool rows inside it indent 54px to line up with its text, up to 560px wide |

Panels you can resize have a handle on their left edge (`ui/resize-handle`): drag, or arrows (16px, Shift for 64px),
Home and End. Their widths are kept per browser under `cowork:panel:<key>` ([`panels.ts`](../web/src/panels.ts)).

### Breakpoints

- **Phone, below 768px** ([`layout.ts`](../web/src/layout.ts)): the rail and channel list move behind the menu button,
  the member list behind the people button, both as sheets over a 60% black scrim. A quick look and the canvas fill the
  screen. Headers drop their button labels (`max-sm:hidden`), keeping icons.
- **Wide, 1280px and up:** the member list stays beside an open quick look.
- Below 360px the root font drops to 12px.

### Spacing

Tailwind's 4px scale, used tightly: 2–8px inside rows, 12–16px around blocks, 24px (`p-6`) only in dialogs and empty
states. Lists breathe through row height, not gaps between rows (1px margin between sidebar rows).

## Elevation and motion

- **Elevation:** nothing on the page has a shadow. Menus, tooltips, dialogs and the @-mention list use `--menu-shadow`,
  because they open over panels of the same colour. Light themes may give a sheet `--sheet-shadow`.
- **`--transition: 150ms ease-out`** for hover colours and backgrounds. Menus open in 120ms (fade and 97% zoom),
  dialogs in 200ms.
- **Alive, not busy:**
  - `.pulse` (1.6s, to 35% opacity) on working dots, "running…" and "waiting for Alex".
  - `.live-glyph`: four dots that breathe in turn (1.4s), the sign of an agent at work, in the live line and a thread's
    status slot (`--running`, `--queued` while starting).
  - A tool row that arrives pulses once (`text/7` fading over 900ms); the live line's ticker rolls up (220ms).
  - A post opened from search is lit with `--accent-dim` for a moment.
  - Streaming text ends in `▍` in `--accent-text`.
- **Reduced motion** turns every animation off; the spinner fades instead of turning.

## Focus and accessibility

- Keyboard focus is a **2px `--focus-ring` outline, 2px outside** (`*:focus-visible` in `main.css`); it replaces the
  ui components' own rings and never moves layout. Inside a scroller a row may draw it inside (`outline-offset: -2px`).
- Text fields show focus as an **accent border** instead (they match `:focus-visible` on a click too). The composer
  tints its border to 60% accent while you type in it.
- Menu rows show focus with the same `text/7` tint as hover.
- Every icon-only button has an `aria-label` and a tooltip or `title`; decorative icons are `aria-hidden`.
- A status shown only as a shape (a thread's slot, a pool's dot) carries its words in `aria-label` and `title`.
- Contrast: words 4.5:1, shapes 3:1, checked by `theme-contrast.test.ts`.

## Icons

[Lucide](https://lucide.dev) (`lucide-vue-next`), stroke icons, in `--muted` at rest and `--text` on hover.

| Size | Where |
|---|---|
| 18px | The rail, the phone's menu and people buttons |
| 16px | Header titles (`#`, lock, speaker), the panel button, dialog close |
| 14px | Sidebar rows, header buttons, menu rows (`size-3.5`), toolbar buttons |
| 12–13px | Tool rows, inside small buttons and cards, the channel link in a thread's header |

## Shared parts

Use these before writing a new one; they live in `web/src/components/ui/` (shadcn-vue on Reka UI, restyled to the
tokens) and `web/src/components/`.

| Part | What it is |
|---|---|
| `Button` | Variants: `default` (accent fill, the one main action), `outline` (secondary actions in cards and dialogs), `ghost`, `secondary`, `destructive`, `link`, and three of Fleet's: `toolbar-icon` (quiet header and row buttons), `toolbar-icon-danger`, `filter` (a toggle in a filter row). Sizes `sm` 32px, `default` 36px, `lg` 40px, `icon*`, `toolbar` 28px, `toolbar-lg` 32px. |
| Menus (`dropdown-menu`) | One look for every menu, in `menu-classes.ts`: `--card-bg`, `rounded-card`, 5px padding, 13px rows at least 30px high, `text/7` highlight, red only for a destructive row, uppercase 11px group labels. |
| `Tooltip` | `--card-bg`, 12px, `rounded-btn`, `--menu-shadow`; the shell waits 300ms before showing one. |
| `AppDialog` (on `ui/dialog`) | Every dialog: a title row with `border-b`, a scrolling body (`px-5 py-4`), an optional footer with `border-t`. `max-w-md`, or `max-w-2xl` when `wide`. |
| `Input`, `Select`, `Textarea`, `Switch` | Fields on `--card-bg` with `border-input` and `rounded-btn`: 36px high (a textarea from 64px). A `SelectItem`'s `detail` slot is said beside it in the list at 12px and 60% (so it reads on a highlighted row too), and never in the box once picked (a provider's kind, or why it can't be picked: "only OpenAI's API"); a disabled item is greyed to 50%. |
| `SettingsPage` (`components/settings/`) | Every page in Settings: a 48px header with the page's name and its own buttons on the right (a back chevron first on a phone), then the title (19px, 650), what it's for (13.5px `--muted`, up to 680px) and the content, up to 820px, padded 22px by 28px (16px on a phone). What was a dialog's footer ends the content. A page inside a section (an agent's) has a `crumb`: "Agents /" in `--muted` before its name on a computer, and the phone's back chevron goes there; its `head` slot can replace the title and description. A `wide` page (New agent, with its summary beside the steps) runs to 1080px. |
| New agent (`components/settings/NewAgent.vue`, `new-agent/*`) | The prototype's guided flow: a row of step pills (a 20px numbered circle; the current one `--accent` on `--accent-dim`, a done one a check on 18% `--running`, one left with something missing on 20% `--idle`), the step beside a 300px summary card ("How @reviewer will work": 12.5px lines under 11.5px `--muted` labels, a missing one in `--idle-text`), which drops under the step below 1100px. Choices are cards with a radio dot (`--accent` border and `--accent-dim` when picked, 55% when they can't be). Something to set up first is a dashed 55% `--idle` box; done, a 9% `--running` one. What's set up inline (a pool, a model provider, a project) sits in a box with a 2px `--accent` rule on the left on a 4% `--accent` wash. |
| `Term` | A settled word explained where it first appears (pool, sandbox, runner, harness, model provider, team agent, personal agent, standing access, who answers, machine; the sentences are in `terms.ts`): the word as it reads in the sentence, with a 1px dotted underline in 70% `--accent-text` 3px below, `--accent-text` on hover and while open. A click, Enter or Space opens a card under it (a dialog named for the word: 300px, `--card-bg`, `--border-strong`, `--menu-shadow`, `--radius-card`, 13px): the word in 13.5px semibold, the sentence, and a 12.5px `--accent-text` link to the page where the thing is, only when you may open it (pools and models are admins'). Escape closes it and goes back to the word. Explain a word once per page, where it first appears, not every time. |
| `EmptyState` | The one empty state: optional icon (28px, 20px `compact`), a title, one line, an optional action. Words: "No … yet" for a list that fills over time, "No … found" for a search. |
| `ErrorNote` | The one inline error: `--error-text` on a 10% `--error` tint with a 30% border, an optional reason, "Try again" when the caller can retry. `compact` for a line under a field. |
| `Spinner` | Four sizes: xs 12, sm 14, md 16, lg 20. |
| `confirmAction()` / `ConfirmHost` | The one "are you sure?" before something that can't be taken back, on the shared alert dialog. Never `window.confirm`. |
| `KindChip` | What a canvas is: 10.5px bold uppercase on `--accent-dim`. `kind` is an artifact's kind (its viewer's chip, from `@/canvas`); `label` is the chip itself, for other canvas kinds. |
| `RelativeTime`, `ResizeHandle` | Times that keep themselves current; a panel's resize grip. |
| `MemberAvatar` | Sizes xs 20, sm 26, md 32, lg 56; initials at 40% of the size. |
| `AgentBadge` | The `AGENT` chip after an agent's name. |
| `AutomationBadge` | The `AUTOMATION` chip after an automation's name, styled as `AGENT` (`--accent-dim`, `--accent-text`). |
| The automation line | An automation's instruction in a thread (`PostItem`): a 2px `--accent` rule on the left, a 6% `--accent` wash, 12.5px `--muted` with the names in `--text` ("**Triage failed deploys** gave this to **fixer** · Rosa's automation · run 41 · fixer's asks go to Rosa"), and the instruction under it in 13px. A thread a run started has a 13px `Zap` in `--accent-text` at the start of its thread line. |
| Runs and a run's page | `components/automations/AutomationRuns.vue`, `AutomationRun.vue`. A run's state is a pill: done (`--complete`), running (`--running`), failed (`--error`), grouped (`--accent-dim`), skipped (`text/8`, `--muted`). Runs skipped one after another for the hourly limit fold into one row ("13 skipped: the hourly limit"). A run's page is a timeline (21px marks, `--running` done, `--error` failed) beside its stream's events, each a mono chip: a command in `--complete-text` on 16% `--complete`, an event in `--idle-text` on 16% `--idle`. A post that joined a run's thread is an automation line with `MessagesSquare`. |
| An approval's card | `PostItem` (a post of kind `approval`): an ask's card (`--idle` border and wash) headed "{automation} asks" (and the person, for everyone else), the question in bold, "Step 2 of 3, an approval" and when it ends; its two answers' buttons only for who answers, "{automation} is waiting for Rosa" with a clock for everyone else. An agent's answer a run posted says "via {automation}" after the AGENT chip. The builder's When picks "A post in a channel" or "A schedule" (day chips, a time, a time zone), as pills in `--accent-dim` when chosen. |
| A draft's card | `components/automations/DraftCard.vue`: an accent card (40% `--accent` border, 6% wash) headed "Automation draft · by scribe", its name, what it does in one sentence and who answers; "Review and turn on" for the project's leads, "Waiting for a lead of … to turn it on" (with a lock) for everyone else, and "on · next run …" once it's on. The builder says "Drafted by scribe" in an accent note and its switch "Off · draft". |
| Webhooks in the builder | When "A webhook": its address in a mono box with a copy button, conditions as "where [field] is [value]", "Deliveries with the same [field] within [30] min go to the same thread". Signing secrets after a save in an accent note, once. Beside it, Deliveries (matched in `--running-text`, "didn't match" in `--muted`, "refused: …" in `--error-text`) and the last delivery's fields as `var` chips a click puts into the last focused step. A "Send to a webhook" step: its address in mono, "when the thread is resolved", and what it promises. On a run's page each try is a mono line (503 in `--error-text`), with Try again for leads. The Automations page lists the allowed hosts; admins change them. |
| Forms and Try it | A form's post (`PostItem`, `meta.form`): a card (`--card-bg`, `--border`) headed by `ClipboardList` and its title with "· a form", its questions in `--muted` beside the answers. In a channel with forms the composer's + is a menu (Add a file, then Forms). The builder's Try it on past events lists what it would have done: a check in `--running-text` (a run), `MessagesSquare` in `--accent-text` (would join), `MinusCircle` in `--muted` (skipped), and how many didn't match. |
| A paused automation | The list: a "paused" pill (16% `--idle`, `--idle-text`), "Paused: … (since …)" under its sentence with `TriangleAlert` in `--idle-text`, and the "Needs someone" filter (paused, drafts, failed runs). The builder: the same reason in an `--idle` note and its switch "Off · paused". Activity: "{automation} is paused · why". |
| `ServiceBadge` | The `SERVICE` chip after a service's name: quieter than `AGENT` (`text/8` with `--muted`), since a service only posts. Its post then says which job it came from in 12px `--muted` ("from deploy.yml on main"). |
| `StatusDot` | An 8px dot: online, working (pulses), waiting (amber, pulses), offline. |
| `ThreadStatusPill` | A thread's state as a pill (All threads, search) or as plain coloured words (a post's thread line). |
| `ThreadDot` | A thread's state in a fixed 16px slot (below). |
| `Toast` (`toast()`) | A one-line confirmation of what you just did ("Saved to Later."), bottom centre on `--card-bg` with `--border-strong` and `--menu-shadow`, 13px, gone after about 3 seconds. It may carry one action in `--accent-text` (`toast(text, { label: 'Undo', run })`, forgetting a memory), and then stays about 6 seconds. Never for errors that need a decision (those are an `ErrorNote` or a card). |
| `ReactionBar`, `ReactionPicker` | A post's reactions: 24px pill chips (`text/4`, yours on `--accent-dim` with a 55% accent border), each emoji once with its count, or the agent's 20px avatar when only an agent added it. The picker is a menu: on an agent's answer the two signals come first, each saying what it does. |

## Patterns from the refresh

### One-line headers

Every page header is one 48px line with a hairline under it: what you're looking at on the left (`#checkout-app`, or
`#checkout-app ›` and the thread's title), quiet `toolbar-icon` buttons on the right, ending with the panel button.
Details that used to be a second line moved to where they're used: a thread's branch behind a branch button, starter and
usage in its ⋯ menu, its agent and sandbox under the composer.

### The channel list (session list B)

- One weight. Read channels are `--muted`; unread ones are `--text` at 500. The open row is `text/8` and `--text`.
- A project is a quiet 12.5px label with a folder icon; its actions (settings, new channel) show on hover and keyboard
  focus (always on a phone).
- A number appears only for mentions (accent fill, 18px round).
- A thread's row has a **16px status slot on the left** (`ThreadDot`); only what needs you is marked:

| State | In the slot |
|---|---|
| Working | the live glyph, `--running` |
| Starting | the live glyph, `--queued` |
| Waiting for you | an amber `?` in a 20% `--idle` circle |
| Waiting for someone else or a pool | an 8px amber ring |
| Sandbox lost | a red `!` in an 18% `--error` circle |
| Done, archived or idle, with unread replies | a 7px `--complete` dot |
| Done, archived or idle, all read | nothing |

Archived threads are never rows: under a channel's threads an **Archived** row (an archive icon, the count on the
right) opens All threads on its Archived filter. An archived thread's pill is `.status-pill.archived`: `--muted` on a 7%
`--text` tint, quieter than every status colour, because nothing will happen in it again. Its note (where the composer
was) has **Continue in a new thread**, an outline button that opens a dialog quoting the thread (a muted card: title,
pill, outcome, branch) above a plain message box, and lists the threads that continue it. A thread that continues one
opens with a **Continues “…”** card above its first post: `--card-bg`, a link icon, the title in semibold and the
archived pill, then "Outcome: … · branch …" in `--muted`; the whole card is a link to the archived thread.

The agent, counts and the state's words go in the tooltip and the `aria-label`.

Under a project's label, before its channels: **Automations** (a `Zap`, its count on the right) and, when the project's
library is on, **Library** (a `BookOpen`). The Library screen (`views/LibraryView.vue`) is the prototype's catalogue: a
210px topic list (each row `--muted`, the open one `text/8`, its card count on the right; a tab strip on a phone) beside
the topic's cards, each a 20px "T" square (18% `--complete`, `--complete-text`), the source thread as a link, an
`unconfirmed` `.status-pill.waiting` (or `confirmed`, `.status-pill.done`), a 12px `--muted` line, its facts as 6px `--accent` dots
(a replaced fact `--muted`, struck through, "replaced on …"), and its other topics as `--accent-dim` pills. A document's square
says "D" (18% `--running`), an artifact's "A" (18% `--queued`). Above the cards, **Latest, newest first**: the prototype's
timeline, a 64px date column, a 10px `--accent` dot with a 3px `--accent-dim` ring and the fact; what a fact replaced sits right
below it, indented 22px a level, its dot `--muted` and its text struck through. The header's right has two quiet tabs,
**Catalogue** and **Filing** (with its count in a `text/8` pill), styled as the topic rows; the Filing tab lists what waits
(the same squares, `to file` as `.status-pill.waiting`, `to confirm` as `.status-pill.working`), the filing rounds each person may see (a `Clock`, the audience as a link to the round's thread, `going` as `.status-pill.working` or `done`) and, for leads, the topic changes. A project's library channel (kind `library`) is never in the sidebar.
A fact nobody has confirmed in six months has an `--idle` dot and, after its date, a 12px `--idle-text`
"possibly out of date" with a `Clock`. A person who may correct a card gets a small outline **Correct** button on its
right; correcting turns the facts into a `Textarea` each (a `Trash2`/`Undo2` toolbar icon to take one off or keep it, and
a date `Input` for "Holds from") and the topics into pills with an `X` (a removed one struck through on a 7% `--text`
tint), with Save and Cancel. Above the topic, each card withdrawn in the last week gets a banner: a `CircleX` in
`--idle-text`, the thread's title as a link, on `--idle` 8% over `--main-bg` with a 40% `--idle` border (the prototype's
`.banner.warn`).

### Settings

Settings is one page beside the rail (`/settings/<section>`, [`settings.ts`](../web/src/settings.ts)): its own list takes the
channel list's place and the page takes the feed's. The rail's gear opens it and is the open item while it shows.

```
┌──────┬──────────────────────┬────────────────────────────────────────────────┐
│ rail │ Settings ← Lumen Labs│ header (48px): the page's name   its buttons   │
│      │ You                  ├────────────────────────────────────────────────┤
│      │   Profile and app…   │ Title (19px)                                   │
│      │ Agents               │ what it's for (13.5px, muted)                  │
│      │   Agents          4  │ content, up to 820px                           │
│      │   Where agents run ● │                                                │
└──────┴──────────────────────┴────────────────────────────────────────────────┘
```

- **The list** (`SettingsNav`) is 244px on `--main-bg`. Its top row is 48px, like the page's header: "Settings" at 15px
  semibold and a quiet "← <server name>" that goes back to wherever you were. Groups are You, Agents, Projects, People,
  Outside services and Server, each a 12.5px `--muted` label 12px below the last.
- **Its rows** are the channel list's: 32px (38px on a phone), 15px icons, `--muted` until hovered; the open row is
  `text/8` and `--text` at 500. A row that does something rather than goes somewhere (New project) is `--accent-text`.
  At the end, quietly: a count (agents, people) or a word ("lead") at 12px `--muted`, or the amber 8px dot when
  something there needs an admin (a pool offline, updates failing), which the rail's gear and the server menu's
  Settings carry too.
- **The rail's gear** carries an 8px dot at its top right (a 2px `--main-bg` ring), for admins only: amber (`--idle`) when
  something needs them, otherwise `--accent` while Get started isn't done. The button's name stays "Settings"; the dot's
  words describe it ("Get started: 2 of 5 done", "A pool is offline").
- **On a phone** the list fills the screen first; a section opens as a page whose header starts with a back chevron
  to the list.
- **Escape** leaves Settings, as it closed the dialogs Settings replaced, unless a dialog or menu is open over the page.
- **An agent's page** (`/settings/agents/<handle>`, Agents stays the open row): a 56px avatar, "@handle" and AGENT at
  19px, and "Team agent · about · ● online" at 13px `--muted`; then tabs (13px, `--muted`, the open one `--text` at 500
  over a 2px `--accent` line), the open tab in the address (`?tab=`). What it may do is cards (`--card-bg`, 1px
  `--border`, `--radius-card`): a header row (16px icon, the name at 14px, a pill chip: `running/14` "enabled" or
  `text/7` "not enabled") over rows of icon, a 12.5px `--muted` key and the value, with its explanation at 12px `--muted`.
  A project's card holds `AgentBoundary`.
- **Get started** (admins, until all five are done) heads the list with no group label: `Sparkles`, the row in `--text`, and
  "1 of 5" as an 11.5px pill on `--accent-dim` in `--accent-text`. Its page is a 6px progress bar (max 360px, `--accent` on
  `text/8`), then one card of five rows: a 24px numbered circle (`text/8`; done, a check on 18% `--running`, the title
  struck through in `--muted`), the title at 13.5px semibold over a 12.5px `--muted` line, and its button on the right (under
  it on a phone). The next thing to do, the first agent, is the hero: a 6% `--accent` wash and an `--accent` circle. Under
  it, "How agents run in CoWork": a 12px `--muted` label and three boxes (`--card-bg`, `rounded-btn`) joined by arrows, a
  column on a phone.
- **Someone who isn't an admin** sees You, Agents (the team agents in their projects and their own, with All, Team,
  Personal and Yours as `filter` buttons), Your machines, their projects and People.
- **Dialogs stay for what you do, not where you go:** the server menu's quick actions (Invite people, New agent, New
  project) and a model provider, which open over their page. Edit agent and an agent's Activity stay dialogs only from a
  channel's member list; in Settings they're an agent's Who it is and Activity tabs.

### Posts

Every post keeps its avatar, name, `AGENT` badge for agents and time, because a channel has several people and agents
(the Copilot app's right-hand bubbles are for one person talking to one agent). A post's thread is **one quiet line**
under it: the status slot, the thread's title in `--text`, "· 3 replies" in `--accent-text`, the agents, and the state
as plain coloured words. Without a thread, "Reply in thread" shows on hover. On hover (and keyboard focus) a post's
tools sit at its top right as 28px outline buttons: edit (your own messages), more (⋯: save for later, remind me, pin),
react, and "Reply in thread". "edited" and "pinned by …" are 12px `--muted` beside the time.

### The composer

A pill at least 44px high (`rounded-composer`, `--card-bg`, `border-border-strong`) that grows with what you type up to
160px, with a 28px round accent send button that's disabled while the box is empty. Its border tints to 60% accent only
while you're typing in it. Under it, one quiet 12.5px line: in a channel, "Mention an agent with @ to start a thread
with it"; in a thread, one line per agent (`SessionLines`): its handle, "team agent" or its harness command, where it runs, the tokens used and whether it's working. In a thread
with agents, a line above those says who gets the reply as you type (`WhoGetsThis`, 12.5px `--muted`): "Only people get
this. Give it to" and each agent's name as a 24px outline pill in `--accent-text`, which puts its mention first; or
"**fixer** gets this, and is told 3 replies are new in the thread", "gets this when it finishes" while it works. A direct
message with one agent has no such line: every message is for it. The box under a canvas says whose mention it adds
("Posts in the thread as **@fixer** and your words"). The @-mention list opens above it
in the menu look.

### An agent at work: the live line

Tool calls are quiet 13px rows (icon, kind, the call in mono) on a hairline to the left, not cards. While the agent
works they sit under **the live line**: the live glyph, a ticker saying what it's doing now ("Reading src/refunds.ts")
and the seconds so far. When the turn ends they fold into one line ("Read 5 files · 14 s") that opens again with a
chevron. A sandbox's start-up folds the same way ("Sandbox ready on pool-01 · 1.2 s"). A failed call says "failed" in
`--error-text`.

### Cards: only when you can act

A card (`rounded-card`, `--card-bg` or a status tint, a status-tinted border) is for something that changes what you can
do, and nothing else:

| Card | Look |
|---|---|
| An ask | 8% `--idle` tint, 45% `--idle` border, an uppercase "Researcher asks" label in `--idle-text`, `default` and `outline` buttons for whoever answers; everyone else sees "Researcher is waiting for Sam", pulsing. |
| An outcome | `--card-bg`, 40% `--complete` border, a "done" pill, the title, the summary, the branch in mono, the meta in 12px `--muted`, "Reopen". |
| A sandbox waiting for its pool, or lost | `SandboxCard`: what happened and what you can do ("Start afresh"). |
| A request | `RequestCard`, in the Mentions dialog under "Needs you": 6% `--idle` tint, 40% `--idle` border; who asked which agent, their post as a quote, why in 12.5px `--muted`, one `default` button that does the fix and `ghost` "Not now" and "Open the post". Done, it turns into a plain card with a `--running-text` "Done". |
| An error | `ErrorNote`. |
| A canvas | `ArtifactCard` and `CanvasCard`: `--card-bg`, a thumbnail or the kind's icon, the title, a `KindChip` and what it is in 12px `--muted` ("plan · v2 · updated 10:04"), and an `outline` "Open". The open one has an accent border. A live kind (Changes) says "live" for its version ("changes · live · opened 10:04"). |
| A live canvas | Changes, in the canvas host: a "live" pill (the live glyph and "live" in `--running-text` on 14% `--running`) where other kinds have the version picker, and "from researcher's workspace" for who made it. Its diff uses `--diff-add`/`--diff-del` at 13% for added and removed lines, `--diff-add-text`/`--diff-del-text` for the +/− counts, and 8% `--accent` for a hunk header. While its runner is away, a "Waiting for researcher's runner" band (10% `--idle`, an `--idle` ring) sits over the last changes, dimmed. |
| A service canvas | A service kind's frame (the Forge), in the canvas host: drawn like a frame kind; its versions are "by forge-service" and its byline "from forge-service". While its service is away, its tab gets an 8px `--idle` ring, the byline "forge-service offline" in `--idle-text` with the ring, and the waiting band ("Waiting for forge-service", what it means for its actions) sits over the frame, dimmed to 60%. |
| Presence in the canvas | Who else is in a thread's canvases, on every kind (`CanvasFaces`, `PresenceStage`). Each member keeps their avatar colour (`avatarColor`) for everything that marks where they are. Faces sit in the canvas header before its buttons: `MemberAvatar` sm (people circles, agents rounded squares) ringed 2px `--panel-bg` then 1.5px their colour; whoever is on another tab at 45% opacity; the one you follow gets a wider ring with a 30% halo and an eye badge. A tab carries 6px dots in their colours (squares for agents). Someone on your canvas but out of sight is a pill at the top or bottom edge (`--card-bg`, a 60% border in their colour, their xs avatar, "Rosa ↓"), and a 12px tick in their colour in a 10px track beside the scrollbar, which also shades your own window at 9% `--text`. Following: a 2px frame in their colour round the body and a bar centred at its top in their colour, white 12.5px text ("Following Rosa · on Split payments spec") and a 20% white "Stop"; bringing everyone here shows the same bar in your colour ("Rosa and Sam are following you"). No ticks on a phone. |
| A document | The Document kind (`components/canvas/document/*`). A formatting bar (`H`, `B`, `I`, lists, link) in a rounded `--panel-bg` strip, the active ones in `--accent-dim`/`--accent-text`. The sheet: `--card-bg`, a `--border` hairline, 720px wide for rich text (`.doc` type) and 860px for code (CodeMirror in the mono stack and the `--code-*` colours). Others' carets: a 2px line in their colour with a flag above it (white 11px semibold on their colour; an agent's adds `AGENT`), their selection at 20% of it. "Show who wrote what" tints each writer's text at 20% of their colour. Under the sheet: "✓ Saved" in `--running-text` (or "Saving…"), "Every change shows for everyone as it's typed.", and an `outline` "Name a version" ("Save as v2" for an artifact's document). Its byline is its source ("In CoWork", "from split-payments.md v1", "split-payments.md · saved as v2"); its version picker lists "Now · everyone writing", the named versions and the versions its edits were grouped into, shown read-only under an `--accent-dim` band ("You're looking at today 14:02–14:31, by Rosa and Sam, read-only."). Its card says "written together" or its newest named version, with who's in it.. Tables are `.doc` tables (14% `--text` hairlines, the header on 5% `--text`), each cell aligned as its column; in a table the bar adds icon buttons for a row below, a column to the right, and deleting either. "Suggesting" (a pen, at the bar's end, `--accent-dim` while on) turns typing into a draft: an `--accent-dim` band with a 45% `--accent` border says so, with `default` "Send suggestion" and `ghost` "Discard". A suggestion's words are underlined in its author's colour (2px, 9% tint) in every paragraph it covers; your own suggestion says "You suggest" with `ghost` "Withdraw" instead of Accept and Reject. |
| A document from a repository | Its byline is the repository and branch ("checkout-app · rosa/split-payments"). When the file changed on the branch, a band over the document: 8% `--idle` with a 45% `--idle` border, "Changed on rosa/split-payments at 11:05" in semibold `--idle-text`, how many changes, `ghost` "Show the change" (the lines in mono on `--main-bg`: − in `--error-text`, + in `--running-text`) and `default` "Bring it in". The footer adds the branch (a branch icon), where the last commit went ("committed 6203031", "pull request into main") and a `default` "Commit to branch", disabled while a change on the branch isn't brought in; without the project's standing access it reads "Ask a lead to commit", and a lead sees "Commit for Rosa". |
| The version picker | `VersionPicker` in the canvas host's toolbar (Canvas history, `mockups/cowork/canvas-versions.html`): a 28px `--main-bg` button with a `--border-strong` hairline (60% `--accent` while open) saying the version shown (a `--running` dot and "Now · …" for the canvas now), opening a 340px menu. Under each day ("Today", "Yesterday", "Mon 14 Dec", 11.5px semibold `--muted`), one row per version: an icon (the dot for now, a bookmark for a named version, a history clock for one grouped from changes), its label in 13px medium ("v2 · Ready for review", "14:02–14:31", "Opened 16:10"), and under it 12px `--muted` who changed it, with their xs avatars; the version shown has `--accent-dim` and a check. A footnote says how versions are grouped. Versions grouped from changes have no number, and a canvas's card says when it was updated, not a version number; an artifact's versions keep theirs. |
| A document from an issue | Its byline is the service and the id ("Linear · LUM-142"; "… · read only here" for a page). Over it, the fields that stay the tool's as pills (`--border`, 12px, the label at 75% opacity: "State Todo", "Priority High"), a line saying the description is written here, and "Open in Linear ↗" in `--accent-text`. "Changed in Linear at 11:05" is the same band as a repository's; its button is "Save to Linear" ("Ask a lead to save", "Save for Rosa"); a page read only here says "Read only here" instead. |
| A Word file | An artifact's `.docx` (decision 7), read only: an `--accent-dim` band "A Word file, read only here. Download it to change it in Word.", then its text drawn as a document (`.doc` type on `--card-bg`, 760px), headings, lists, tables and emphasis kept, its own styles left out. Its chip is `docx`. |
| A canvas action's ask | The ask's card ("researcher asks"): the action's title in bold, "(from the PR 42 canvas)" as an accent link that opens it, the action in mono with its description in `--muted`; whoever answers gets `default` "Allow", `outline` "Deny" and `ghost` "Open the canvas"; answered, it says who chose what and what came of it ("Alex chose “Allow” · Merged pull request 42 into main."). |
| A canvas service in Canvas packages | A `Service` pill beside `Custom`, and a line under the package: "forge-service hasn't connected yet" or "offline since 10:17" with an `--idle` ring in `--idle-text`, "forge-service is online · on forge-box" with an 8px `--running` dot in `--running-text`. Its one-time code shows once, after the install or "New code", in a card: the code in 16px mono with letter spacing on `--main-bg`, a Copy button, and the server's address. An action that asks has an `asks` pill (16% `--idle`, `--idle-text`). |
| A preview | Preview, in the canvas host: the same "live" pill and byline; an address bar (a `toolbar-icon` reload, then a pill on `--main-bg` with a globe, the address in mono and "· from researcher's workspace" in `--muted`) over the page in a white frame. The page draws itself, so it keeps its own look. The waiting band is Changes'. Its actions (read, click, screenshot) are the agent's, in the thread as `cowork_canvas_act` tool rows. |

### A frame kind's page

A canvas package's own page (Plan) runs in a sandboxed frame, but should look like part of CoWork. The canvas SDK puts
CoWork's theme on the page's `:root` before its first paint, as the same variables (`--card-bg`, `--text`, `--muted`,
`--border`, `--border-strong`, `--accent`, `--accent-text`, `--running`, `--error-text`, `--radius-card`,
`--font-sans-stack`, …) with `data-theme="dark"` or `"light"`, and again when the theme changes. A package's CSS uses
them, with its own fallbacks for a page opened on its own; the frame sits on `--card-bg` with a hairline and
`rounded-card`. The frame can't load the app's own fonts, so `--font-sans-stack` falls back to the system's sans.

### A private line

What only one person sees under their own post (`PrivateLine`): where an agent they mentioned didn't take it. Not a card
and not a post by the agent: a 12.5px `--muted` line on an 8% `--idle` tint (9% `--running` once fixed), under the
post's text at its indent, with an uppercase 11px "Only you can see this", the reason in `--text`, who has been asked in
`--muted`, and a close button. Everyone else sees nothing.

### A side conversation

What only one person and an agent see beside a thread (side conversations, `SideTabs`, `SideConversationPane`,
`AboutCard`, `.body .cite` in `app.css`), in the **private** colour: `--private` (`#a78bfa` dark, `#6d4fc4` light) for shapes only (the
lock, a tab's underline), `--private-dim` (10% dark, 7% light) for washes and `--private-line` (35%, 32%) for lines. The
thread pane gets tabs under its header, 13px `--muted` with a 2px underline: "Thread" (accent) and one per side
conversation, a lock, the agent's handle and 11px "only you" (private). The side conversation's feed sits on a
`--private-dim` wash, under a dashed `--private-line` banner (12.5px `--muted`, the first sentence in `--text`) that says
who sees it, or, when the agent isn't in the thread's channel, that it reads this one thread because you can. Its first
message carries the about card (a 3px `--private-line` rule on the left: "About fixer's message in “…”" and "Open the
thread" in `--accent-text`, the post's first two lines). The reply box has a `--private-line` border, the about chip on
top (12px on `--private-dim` with a `--private-line` hairline) and "Only you see this" under it. An agent's cites are
20px pill chips where it wrote them in its answer, so the sentence still reads (a `--border-strong` hairline, a 14px
face, "Sam Okafor · 10:26"). Under Direct
messages, a row with a side conversation adds a second 11.5px `--muted` line: a lock and "about …".

### A whiteboard's chrome

On a whiteboard (`components/canvas/whiteboard/WhiteboardView.vue`) everything that isn't the drawing floats on it as a
`--card-bg` tray with a `--border-strong` hairline and `--menu-shadow`: the tools down the left edge (a 12px radius, 34px
buttons, the pressed one on `--accent-dim` in `--accent-text`), along the bottom on a phone with only select, pen, sticky
and text; the zoom (−, the percentage, +, Fit) bottom right, top right on a phone; a selection's bar (colours, shapes,
Edit text, Delete) over what's selected. Others' cursors are an arrow in their colour with a name label: a person's
label rounded 10px, an agent's 5px, as faces are. A read-only board says why in a pill at the bottom ("Read only: this
thread is archived.") and shows no tools. A document in an archived thread says the same in its foot, in `--muted`, with
no toolbar and no "Name a version". A package's canvas (a plan, a frame or service kind) in an archived thread says it in a
`--muted` line on 6% `--text` above its page, its byline says "read only: the thread is archived" and the page gets
`can.write` false; in an archived thread the canvas has no "Ask … to change this…" and no "+".

### Bars

Something an admin must know about everywhere (no pool online) is a bar across the top of the window, not a card:
13px on a 12% `--idle` tint with a 35% `--idle` line under it, an icon in `--idle-text`, and the way to fix it as an
accent link on the right (`PoolBar`).

### The member list

Flat on `--panel-bg` beside the page, with sentence-case labels ("People — 4", "Agents — 2") and 26px avatars. Services
that may post in the channel come last, apart ("Services — 1", "service · posts only"): they aren't members. So do the
automations that watch it ("Automations here — 1", "gives work to fixer", or "started this thread"), and the composer says
"⚡ Triage failed deploys watches this channel" under its hint. A
personal agent with no runner says "no runner yet", in `--idle-text` with "connect one" for its owner. An
agent's Activity and Edit buttons show over the end of its row on hover (in the row on touch screens). The header's
panel button hides and shows it, kept per browser under `weave:members-hidden`.

## Words on screens

- Sentence case everywhere: "Invite an agent", "Where agents run", not "Invite An Agent".
- "…" not "...". "Try again" not "Retry". "Couldn't load …" for a failure.
- Use the settled domain words (`AGENTS.md`): team agent, personal agent, pool, sandbox, workspace, harness session.
- Say what's happening in plain words: "waiting for Sam", "sandbox lost", "pool-01 has room (1 of 4 free)".
- Invented data only in screenshots and fixtures: Alex, Rosa, Sam, Lumen Labs, #checkout-app.

## Changing the design system

- A token comes from Fleet first where Fleet has one (the refresh added `--border-strong` that way). A new token gets a
  value in **every** theme block and, if it's text or a surface, a place in `theme-contrast.test.ts`.
- A new shared part goes in `web/src/components/ui/` with a comment saying what it's for and when to use it.
- A change to how CoWork looks starts as a mockup the user agrees to (`AGENTS.md`, "Before building anything"), and
  this document changes in the same PR as the code.
