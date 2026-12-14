# Clients, notifications and presence: how the leading chat and collaboration products do it

Product research only, gathered 14 December 2026. Each point links to a primary source (official docs, help centres,
engineering blogs, specs) where one exists. **[unverified]** means only third-party sources confirm it, or the source was
ambiguous.

---

## 1. Slack

**Notification preferences** ([Configure your Slack notifications](https://slack.com/help/articles/201355156-Configure-your-Slack-notifications))
1. The global setting "What to notify you about" has two values: **Everything** or **Mentions and direct messages**.
   "Nothing" comes from unticking Desktop and/or Mobile under "How to notify you", or from muting a channel.
2. Per-channel exceptions: when you're on "mentions and DMs", you can set channels or DMs to notify you about everything.
3. Threads: the "Someone replies to a thread you're following" toggle. Thread replies always show in **Activity**.
   Keywords in threads you don't follow don't notify you.
4. **Channel keywords**: not case-sensitive, but only exact matches notify you. Matches are highlighted.
5. A separate set of mobile overrides: notify for VIP messages while paused or in focus (paid plans), and when
   "a huddle starts in one of your channels or DMs".

**Desktop vs mobile delivery** (same page): by default a mobile push is sent **1 minute after the desktop screen locks,
or 10 minutes after Slack stops detecting cursor activity**. You change it under "When I'm not active on desktop"
(desktop) or "Notify me on mobile" (phone). "Immediately, even if I'm active" sends to both at once.

**Schedule and pause** ([Pause your Slack notifications](https://slack.com/help/articles/214908388-Pause-notifications-with-Do-Not-Disturb))
- The notification schedule (Every day / Weekdays / Custom, with start and end times) pauses notifications outside the
  hours you set. A personal schedule overrides the workspace default.
- Pause notifications: pick a duration or Custom, or use `/dnd for 15 mins`, `/dnd until 5pm`, `/dnd off`. Others see
  a snooze icon next to your name.
- **Who can break through:** someone DMing you can override the pause "to notify you about an urgent message **once per
  day**". The button was historically labelled "Notify anyway"; the current wording is [unverified]. Messages from **VIPs**
  can be allowed through (paid plans; the 300-VIP cap is [unverified]).

**Status and presence** ([Set your Slack status and availability](https://slack.com/help/articles/201864558-Set-your-Slack-status-and-availability))
- Custom status (emoji + text) has "Remove status after…" on desktop and "Clear after" on mobile. You can schedule a
  status with a start and end time, up to **five scheduled statuses**. A status can also pause notifications until it
  expires.
- Automatic statuses cover being in a huddle, in focus mode, or outside working hours.
- **Active / away:** you're active while Slack is open on desktop or mobile. You're "away after **10 minutes of desktop
  inactivity**, or if you navigate away or close the app on your mobile device". You can set away or active by hand.

**Email** ([Guide to Slack notifications](https://slack.com/help/articles/360025446073-Guide-to-Slack-notifications),
[Guide to email notifications](https://slack.com/intl/en-de/help/articles/360042339754-Guide-to-email-notifications)):
emails cover mentions, DMs and followed-thread replies, and only when you're not active on desktop. They are bundled and
sent **every 15 minutes or once an hour**. They're on by default if you haven't enabled mobile notifications.

**Huddles on mobile:** you can start and join huddles in the iOS and Android apps, and move a huddle between devices by
joining from the other one. Confirmed only by third-party guides; Slack's help article didn't come up [unverified].
**Actionable notifications** (reply or mark read from the push): I couldn't find a Slack help page for these [unverified].

---

## 2. Discord

Discord's help centre (support.discord.com) returned HTTP 403 to fetches, so some of this rests on search snippets of its
articles.
- **Server notification settings:** All messages / Only @mentions / Nothing, per server, with per-channel overrides and
  timed mutes. **Suppress @everyone and @here** and **Suppress all role mentions** are separate per-server toggles. Muting
  a channel or server alone does *not* stop @everyone notifying you
  ([How do I stop @everyone mentions](https://support.discord.com/hc/en-us/articles/215253148-How-do-I-stop-everyone-mentions-from-select-servers)).
- **Push only when away from desktop:** User Settings → Notifications → **Push Notification Inactive Timeout**. Mobile
  pushes are held while you're active on desktop, and sent once you've been idle longer than the timeout. A Discord staff
  reply in the [community forum](https://support.discord.com/hc/en-us/community/posts/360049313814-MOBILE-PUSH-NOTIFICATIONS-REMOVED-Bring-them-back-)
  says it has no "both at once" option and only pushes messages the server thinks are unread. The range of values (1 min
  up to several hours) is [unverified].
- **Presence:** Online (green), Idle (yellow moon), Do Not Disturb (red), Invisible (shows as offline), plus Streaming
  (purple). Idle, DND and Invisible can be set for a duration. Automatic idle after **10 minutes without input** on desktop,
  or when the screen locks, is from third-party client-code analysis [unverified]. DND silences desktop notifications.
  Custom status and activity status (the game being played) are hidden while Invisible.
- **Typing indicator:** `POST /channels/{id}/typing` shows typing for **10 seconds**, or until the user sends a message,
  and fires a `TYPING_START` gateway event. There is no "typing stopped" event, so clients resend about every 8–9 s
  ([Discord API: Trigger Typing Indicator](https://docs.discord.com/developers/resources/channel)). Typing still shows
  while Invisible [unverified, third-party].

---

## 3. Microsoft Teams

**Presence** ([User presence in Teams](https://learn.microsoft.com/en-us/microsoftteams/presence-admins),
[Change your status](https://support.microsoft.com/en-us/office/change-your-status-in-microsoft-teams-ce36ed14-6bc9-4775-a33e-6629ba4ff78e))
- States you set: Available, Busy, Do not disturb, Be right back, Appear away, Appear offline.
- States Teams sets: Available, Busy, In a call, In a meeting, **Presenting** (DND, on by default), **Focusing**, Away,
  Away last seen *time*, Offline, Out of office, Status unknown.
- Precedence, from most to least available: Available > Busy > In a meeting > In a call > DND > BRB > Away > Offline. You
  can only choose a status *less* available than the one Teams works out.
- **Away** comes on after "a few minutes" of inactivity or when the computer locks; Offline when it sleeps. On mobile,
  you're Away as soon as Teams goes to the background, and **Offline after 24 h**. With several devices, the one used most
  recently decides.
- A status you set yourself lasts for its duration, or by default: Appear offline indefinitely, Busy or DND for 1 day,
  anything else for 7 days.
- **DND:** you still get chat messages but no banners, and calls go to voicemail. The **priority access** list
  (Settings → Privacy) lets those people's banners and calls through.

**Urgent messages** ([Messaging policies](https://learn.microsoft.com/en-us/microsoftteams/messaging-policies-in-teams)):
the sender marks a message Urgent, and the recipient is notified **every 2 minutes for 20 minutes** or until they read
it. Admins control this with the "Send urgent messages using priority notifications" policy. Whether urgent messages get
through DND is contradicted between third-party sources and not stated in Microsoft Learn [unverified].

**Quiet time on mobile** ([Quiet time in Teams for mobile](https://support.microsoft.com/en-us/office/quiet-time-in-microsoft-teams-for-mobile-devices-174c4d2d-c7c1-4228-80a7-031c14f9bcf2)):
Notifications → Block notifications → during quiet hours. You set certain hours each day and/or all-day quiet days. It
follows the device's time zone, can sync across Teams and Outlook mobile, and is invisible to others (Microsoft suggests a
status message). There's also an option to block mobile notifications while active on desktop [unverified wording].
**Activity feed:** Teams' notification centre (mentions, replies, reactions) with filters; I didn't fetch a primary page
for it.

---

## 4. Linear

- **Inbox is the notification centre** ([Inbox](https://linear.app/docs/inbox)). Everything you're subscribed to lands
  there: you're subscribed when you create, are assigned, or are mentioned. A **Priority** tab splits what needs you from
  plain updates. The Inbox keeps at most 2,000 open notifications.
- **Snooze:** press `H` and give a natural-language time ("Jan 3 10am", "next quarter"); the item comes back then. You can
  also set **reminders** on issues, documents and projects. Keyboard shortcuts: `U` read/unread, `Backspace` delete,
  `Shift S` unsubscribe.
- **Settings** ([Notifications](https://linear.app/docs/notifications)) are per channel: Desktop, Mobile, Email, Slack.
  Each channel turns notification types on or off in bundles. Desktop, mobile and Slack are real-time. **Email** is
  immediate or a digest, delayed "based on urgency" and only sent if you haven't read it in the Inbox. Delivery "may be
  routed to an active desktop app or browser session". **Linear doesn't support new browser web-push subscriptions**: for
  desktop alerts you need the desktop app.
- **Agents on mobile:** sessions delegated to an agent show live in the mobile app, and you can steer them with
  follow-up messages (March 2026, seen only via a changelog mirror). **Coding sessions on mobile**
  ([changelog 30 Jul 2026](https://linear.app/changelog/2026-07-30-coding-sessions-on-mobile)) adds a **Delegated**
  section under My Issues on iOS and Android, with each session's status. The iOS app stops notifying you about an agent
  chat you're already looking at (changelog, around September 2026).
- **Agent asks:** an agent posts an *elicitation* activity. The `select` signal shows choices, and the person can still
  answer in free text; the `auth` signal shows a link to connect an account; a person can send `stop`
  ([Agent signals](https://linear.app/developers/agent-signals)). Whether an elicitation sends a push was [unverified].

---

## 5. GitHub

([Configuring notifications](https://docs.github.com/en/subscriptions-and-notifications/get-started/configuring-notifications))
- **Inbox** on web and in GitHub Mobile (they sync), plus email. Inbox items are kept 3 months unless saved.
- **Custom routing:** email notifications go to a different verified address per organisation. An organisation can
  require an address on its own domain.
- **GitHub Mobile push** covers four things: direct mentions, assignments, PR review requests, and **requests to approve a
  deployment**. **Working hours** (custom hours) limit when pushes come.
- **Approving deployments from a phone** ([changelog, Apr 2021](https://github.blog/changelog/2021-04-01-reviewing-deployments-on-github-mobile/)):
  you approve or reject jobs waiting for review, and the push opens the review dialog. Per GitHub staff, that dialog
  opens *only* from a notification, not from the workflow-run screen
  ([discussion #110751](https://github.com/orgs/community/discussions/110751)).
- **Copilot coding agent** (now "Copilot cloud agent") puts 👀 on the issue when it starts. When it's done it opens a PR
  and **requests your review**, and that request is the notification
  ([Using Copilot to work on an issue](https://docs.github.com/en/copilot/using-github-copilot/coding-agent/using-copilot-to-work-on-an-issue)).
  No agent-specific push type exists. You can assign an issue to Copilot from GitHub Mobile.

---

## 6. Self-hosted push: Mattermost, Zulip, Rocket.Chat, Matrix

The common problem: Apple and Google tie push credentials to the app's signing. "It's impossible for a single app in
their stores to receive push notifications from multiple, mutually untrusted, servers"
([Zulip docs](https://zulip.readthedocs.io/en/latest/production/mobile-push-notifications.html)). So every self-hosted
product with store apps runs a **central relay** that holds the APNs and FCM credentials.

- **Mattermost** ([Mobile FAQ](https://docs.mattermost.com/deployment-guide/mobile/mobile-faq.html),
  [Host your own push proxy](https://docs.mattermost.com/deployment-guide/mobile/host-your-own-push-proxy-service.html)):
  store apps must use Mattermost's **Hosted Push Notification Service (HPNS)**, which the FAQ ties to a paid subscription.
  If you build your own apps, you run your own open-source MPNS with your own certificates. Push content is set with
  `PushNotificationContents`, one of `generic_no_channel`, `generic` (default), `full`, or `id_loaded`
  ([site config](https://docs.mattermost.com/administration-guide/configure/site-configuration-settings.html)). With
  **ID-only** (Enterprise), the payload carries only IDs and the app fetches the content from the server when the push
  arrives, so APNs and FCM never see it, at the cost of a slower display.
- **Zulip** (same docs): servers register with the **Mobile Push Notification Service** (the "bouncer"). It's free up to
  10 users per organisation, paid or Community plan above that. **E2EE push** (Server 12.0+, April 2026, with a current
  app): each device has a 256-bit key and payloads are encrypted with libsodium `secretbox` (XSalsa20-Poly1305). The
  bouncer, Apple and Google see only the token, an opaque key id, the ciphertext and the priority. The limits: no
  protection from a malicious Zulip server, keys rotate about every 30 days (so forward secrecy is partial), and timing
  and size still leak. The bouncer code is open source (`zilencer`).
- **Rocket.Chat** ([Push](https://docs.rocket.chat/docs/push), [Plans](https://docs.rocket.chat/docs/our-plans)): uses
  `gateway.rocket.chat` and requires a registered workspace. The Community plan caps it at **10,000 pushes a month**.
  You can run your own gateway with your own app builds.
- **Matrix / Element**: the client registers a *pusher* on its homeserver, which evaluates push rules and calls the
  **Sygnal** push gateway, which calls FCM or APNs. Element sends only `(event_id, room_id)` for privacy, and the app
  fetches the rest. A gateway is tied to its app build
  ([Sygnal applications](https://github.com/matrix-org/sygnal/blob/main/docs/applications.md),
  [Element notifications](https://github.com/element-hq/element-android/blob/develop/docs/notifications.md)).
  **UnifiedPush** lets Android users choose a distributor (ntfy, NextPush, FCM) through a Matrix gateway
  ([Element UnifiedPush](https://github.com/element-hq/element-android/blob/develop/docs/unifiedpush.md),
  [UnifiedPush gateways](https://unifiedpush.org/users/gateway/)).

---

## 7. Web Push and PWAs

- **Specs:** RFC 8030 Generic Event Delivery Using HTTP Push ([rfc8030](https://datatracker.ietf.org/doc/html/rfc8030)),
  RFC 8291 Message Encryption for Web Push ([rfc8291](https://datatracker.ietf.org/doc/html/rfc8291)), RFC 8292 VAPID
  ([rfc8292](https://datatracker.ietf.org/doc/html/rfc8292)). A self-hosted server signs with its own VAPID key and
  encrypts end-to-end to the browser's key. **No relay and no vendor account are needed**: this is the one push path a
  self-hosted product controls fully.
- **iOS/iPadOS 16.4+** ([WebKit blog](https://webkit.org/blog/13878/web-push-for-web-apps-on-ios-and-ipados/)): web push
  only works for **Home Screen web apps** (manifest `display: standalone|fullscreen`). The permission request must come
  from a user gesture, delivery goes over APNs with no Apple Developer account, Focus filtering applies per web app, and
  the **Badging API** works. In a plain Safari tab, `Notification` is undefined.
- **Notification `actions` buttons** ([caniuse/BCD](https://caniuse.com/mdn-api_serviceworkerregistration_shownotification_options_actions_parameter)):
  supported in Chrome 48+, Edge 18+, **Firefox 152+**, Chrome Android and Samsung Internet. **Not supported in Safari on
  macOS or iOS (through 27.x)**: the option is ignored, so a notification can't carry "Approve" or "Deny" buttons on
  Apple platforms. Tapping it opens the app, where the action happens.
- **`notificationclick`** works in Chrome, Edge, Firefox and Safari 16+ desktop. BCD lists iOS Safari as unsupported
  ([caniuse](https://caniuse.com/mdn-api_serviceworkerglobalscope_notificationclick_event)), but in practice it fires in
  Home Screen apps with known bugs: [252544](https://bugs.webkit.org/show_bug.cgi?id=252544) (fixed),
  [268797](https://bugs.webkit.org/show_bug.cgi?id=268797) (open, sometimes doesn't fire),
  [259212](https://bugs.webkit.org/show_bug.cgi?id=259212) (`openWindow` ignores the URL). Deep links on iOS need
  workarounds.
- **Declarative Web Push** ([WebKit blog](https://webkit.org/blog/16535/meet-declarative-web-push/)), iOS/iPadOS 18.4 and
  macOS 15.5: the payload is JSON with `"web_push": 8030`, a `notification` (title required), `navigate` (the URL to
  open, required) and an optional `app_badge`. It needs **no service worker**. If a service worker exists, it can replace
  the proposed notification. It has no silent-push penalty, and survives ITP removing the service worker. The article
  says nothing about actions.
- **Badging API** `navigator.setAppBadge` ([caniuse](https://caniuse.com/mdn-api_navigator_setappbadge)): Chrome and Edge
  81+ desktop, Safari 17+ macOS, iOS 16.4+. Not in Firefox or Chrome Android.

---

## 8. Native shells, and what native buys over a PWA

- **Tauri 2** (stable 2 Oct 2024; [Wikipedia](https://en.wikipedia.org/wiki/Tauri_(software_framework))) builds for
  desktop, iOS and Android on the system webview. Desktop installers are a few MB, against roughly 85–150 MB for Electron,
  which bundles Chromium (third-party measurements). Tauri's official notification plugin is **local only**; remote push
  needs a community plugin (APNs and FCM), e.g. [tauri-plugin-notifications](https://crates.io/crates/tauri-plugin-notifications).
- **Capacitor** wraps the same web app for iOS and Android, with an official
  [push plugin](https://capacitorjs.com/docs/apis/push-notifications) (an APNs token on iOS, an FCM token on Android).
  It's a natural shell if the web app is already a PWA.
- **What native adds:** a direct APNs or FCM token, and **action buttons on the iOS lock screen** (notification categories,
  e.g. Approve or Reply, which Safari web push lacks). On top of that:
  - **Critical alerts** sound through mute and Focus, but need an Apple entitlement granted on request, and rarely
    ([entitlement](https://developer.apple.com/documentation/bundleresources/entitlements/com.apple.developer.usernotifications.critical-alerts)).
  - **Live Activities** can be updated or started by push (push-to-start from iOS 17.2, broadcast channels from iOS 18;
    [ActivityKit push](https://developer.apple.com/documentation/activitykit/starting-and-updating-live-activities-with-activitykit-push-notifications)).
    They suit "agent working…" progress on the lock screen.
  - **CallKit / PushKit** gives native incoming-call UI for voice. Since iOS 13 every VoIP push must report a call to
    CallKit, or iOS kills the app.
- **Costs:** Apple Developer Program **$99 a year**, Google Play **$25 once**, plus store review. For a self-hosted
  product, push from store apps **needs a relay you run** that holds the APNs and FCM keys, with registration, abuse limits
  and, ideally, content-free or encrypted payloads (section 6). Alternatives: each operator builds their own apps, or
  Web Push only.

---

## 9. Agent-era tools: how they reach a person

| Tool | Finished | Needs input / approval | From a phone |
|---|---|---|---|
| **GitHub Copilot coding agent** | requests your review on its PR, which notifies you ([docs](https://docs.github.com/en/copilot/using-github-copilot/coding-agent/using-copilot-to-work-on-an-issue)) | you steer it with PR comments | GitHub Mobile: assign issues, review PRs, approve deployments |
| **Linear agents** | session status in Inbox and in My Issues → Delegated | elicitation with `select` options / `auth` link ([signals](https://linear.app/developers/agent-signals)) | iOS and Android show live sessions and let you steer ([changelog](https://linear.app/changelog/2026-07-30-coding-sessions-on-mobile)) |
| **Cursor cloud agents** | Slack message with a PR link ([Slack integration](https://docs.cursor.com/ja/integrations/slack)); desktop OS notifications since 1.5 | desktop notification "input required" | web app installable as a PWA ([blog](https://cursor.com/blog/agent-web)); iOS app; Android "planned" [unverified] |
| **Devin** | Slack DM on status updates, per session or from your profile settings ([release notes](https://docs.devin.ai/release-notes)) | optional "wait for plan approval"; it sleeps until @-mentioned | through Slack |
| **Claude Code** (Remote Control) | push to the Claude app: "Push when Claude decides" ([docs](https://code.claude.com/docs/en/remote-control)) | "Push when actions required": permission prompts and questions, answered from the phone; prompts stay open until answered | iOS and Android; **no pushes while you type in the terminal**; `CLAUDE_CLIENT_PRESENCE_FILE` marks "at the machine" |
| **OpenAI Codex** | ChatGPT app push when a task finishes (Remote Control pairing) | approve commands from the phone | there are open delivery bugs ([#32908](https://github.com/openai/codex/issues/32908)) [mostly unverified, no official doc found] |

Patterns: (a) "done" is turned into the product's existing review request (a PR review, an inbox item); (b) "needs
input" is a separate, louder channel that can be switched off on its own; (c) the phone is held back while the person
is active at the main client (Claude Code's typing check, Slack's and Discord's desktop-idle rules); (d) approval on a
phone opens a dialog from the notification, not a lock-screen button (GitHub, and Safari web push can't do buttons
anyway).

---

## 10. Speed budgets (published numbers)

- **Slack**, 2019 desktop rebuild: "launches **33% faster**", calls joined up to 10× faster, up to 50% less memory
  ([Slack blog](https://slack.com/blog/productivity/introducing-a-more-efficient-slack-desktop-experience)). It was an
  incremental React/Redux rewrite that kept Electron and loads data lazily. **Service workers at Slack**: a CDN-cached
  HTML shell, a persisted Redux store and a service worker cut boot time **by more than 50%**
  ([post](https://medium.com/several-people-are-coding/service-workers-at-slack-our-quest-for-faster-boot-times-and-offline-support-3492cf79c88)).
  "Making Slack faster by being lazy" reports a 10% load-time gain
  ([part 1](https://slack.engineering/making-slack-faster-by-being-lazy/),
  [part 2](https://slack.engineering/making-slack-faster-by-being-lazy-part-2/)).
- **Discord**: Android startup change gave a **~20% faster launch** on the median device
  ([patch notes, 3 Feb 2025](https://discord.com/blog/discord-patch-notes-february-3-2025)). Video embed start p90
  went **600 → 275 ms**, and Rust upload retries cut latency about 15%
  ([patch notes, 8 Dec 2025](https://discord.com/blog/discord-patch-notes-december-8-2025)). A late-2026 Rust client
  rewrite ("Phoenix") claims under 1 s Android launch against about 3 s + 2 s today; this is from news coverage
  ([InfoQ](https://www.infoq.com/news/2026/11/discord-rust-rewrite-gpui-zed/)), not measured by Discord [unverified].
- I found no published **message-send latency** budget (send to on-screen) from Slack or Discord.
