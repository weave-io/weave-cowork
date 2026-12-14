# Calls and meetings: research notes

Gathered 14 December 2026 for the calls-and-meetings prototype, from official docs where possible. Anything only third
parties said is marked [third-party] or [unconfirmed].


Web research only. Official docs are preferred. **[unconfirmed]** marks anything only third-party sources say, or that I couldn't check. Some pages give summaries rather than quotes because the fetch tool paraphrases them.

---

## 1. Slack huddles

**Starting one and limits**
- **Starting:** open a channel or DM and click the headphones icon at the top (on mobile, tap the headphones in the header). "When you start a huddle, anyone in the conversation will be able to join." A copied huddle link also starts the huddle when someone opens it. Frontline members can join but can't start one. [Use huddles in Slack](https://slack.com/help/articles/4402059015315-Use-huddles-in-Slack)
- **Participants:** 2 on the free plan. Paid plans allow "up to 50 participants, but only 25 can enable video at a time." [same](https://slack.com/help/articles/4402059015315-Use-huddles-in-Slack). The marketing page also gives the free plan a 30-minute cap **[not checked on the page itself]**. [Huddles feature page](https://slack.com/features/huddles)
- **Inviting people from outside the conversation:** you can invite anyone, but people outside the channel or DM "won't be able to see the messages in the conversation or the huddle thread." For a private conversation, anyone in the huddle can approve a "Request Access". [same](https://slack.com/help/articles/4402059015315-Use-huddles-in-Slack)
- **Ending:** a huddle closes automatically when the last person leaves. [same](https://slack.com/help/articles/4402059015315-Use-huddles-in-Slack)

**The huddle thread and its canvas**
- Each huddle has "a dedicated message thread to share notes, links, and files during the discussion". The thread opens inside the huddle window.
- The thread stays in the channel or DM afterwards, under the "huddle started" message. You can set a topic from the gear icon.
- Each huddle also has a notes canvas, reachable afterwards from a tab on the conversation. [same](https://slack.com/help/articles/4402059015315-Use-huddles-in-Slack)
- **April 2026:** an "Add to thread" option shares a file, canvas or message straight into the huddle thread. [Slack updates and changes](https://slack.com/help/articles/115004846068-Slack-updates-and-changes) **[unconfirmed: only the search summary said so]**

**Screen sharing and drawing**
- "Up to two people in a huddle can share their screen at a time."
- Anyone in the huddle can click the pencil icon to draw on a shared screen. Drawing works on desktop only (Mac and Windows).
- System audio can be shared. [same](https://slack.com/help/articles/4402059015315-Use-huddles-in-Slack)

**Captions and recording**
- Captions are English only and "will not be saved once the huddle ends." [same](https://slack.com/help/articles/4402059015315-Use-huddles-in-Slack)
- **Recording:** huddles have no record button. The help page says nothing about recording; the only things kept are the AI notes and, if admins allow it, the transcript.
- Slack's recordings are **clips**: separate audio or video messages of up to 5 minutes, posted in a conversation, with a "Generate transcript" option. [Record audio and video clips](https://slack.com/help/articles/4406235165587-Record-audio-and-video-clips-in-Slack)

**AI huddle notes** ([Use AI to take huddle notes](https://slack.com/help/articles/31377193680019-Use-AI-to-take-huddle-notes-in-Slack))
- **Off by default:** "someone in a huddle needs to turn AI notes on". On desktop, click AI notes: Off, then Start AI notes, then Start.
- **On automatically:** any channel member can set "Start AI notes automatically for every huddle in #channel" in channel settings, unless admins have restricted it.
- **What it uses:** "your real-time conversation and messages in the huddle thread".
- **What it produces:** a **canvas posted in the huddle thread** when the huddle ends, listing the people in the huddle, topics discussed, action items and citations.
- **Who sees the notes:** "Anyone in the channel or DM where the huddle took place." The canvas can be shared like any other canvas.
- **Transcript:** "If permitted by your admins, a huddle transcript is embedded in the notes canvas, but won't show up in search results."
- **Consent and control:** "Everyone in the huddle will be notified when notes are started, stopped, or canceled." Anyone in the huddle can stop, resume or cancel the notes; cancelling deletes them.
- **Who can use it:** members only, not guests. It doesn't work in huddles with external people or guests.
- **Plans:** "Available on paid plans". Slack's AI guide lists huddle notes under Pro, Business+ and Enterprise+. [Guide to AI features in Slack](https://slack.com/help/articles/25076892548883-Guide-to-AI-features-in-Slack)
- **Languages:** not stated **[unconfirmed]**.
- **First announced:** around September 2024. [Engadget](https://www.engadget.com/ai/slack-ai-will-generate-transcripts-and-notes-from-huddles-120026621.html)

---

## 2. Microsoft Teams

**Intelligent recap** ([Learn: Intelligent recap](https://learn.microsoft.com/en-us/microsoftteams/intelligent-recap-calls-meetings), updated 2 Dec 2026)
- **Where:** the **Recap** tab in the meeting's chat and calendar entry, after the meeting.
- **What it includes:**
  - AI meeting notes and AI recommended tasks
  - personalised timeline markers: when your name was mentioned, when screens were shared, and when people joined or left
  - speaker timeline markers
  - chapters and topics you can jump to
  - audio recap (preview) and video recap
- **Requirements:**
  - a Teams Premium or Microsoft Copilot licence
  - a **saved transcript** for the full recap
  - a recording policy for chapters, speakers and topics
  - Copilot-licensed organisers can get AI summaries without saving a transcript
- **Events:** the recap is visible only to organisers, co-organisers and presenters.
- **Calls:** VoIP calls get notes, tasks, mentions and chapters. Phone (PSTN) calls get notes and tasks.
- **Minimum lengths:** AI summaries need a meeting of at least 5 minutes **[from the search summary]**; video recap needs at least 10 minutes.

**Facilitator agent** ([Support: Facilitator](https://support.microsoft.com/en-us/teams/copilot/facilitator-in-microsoft-teams-meetings), [Learn admin: Set up Facilitator](https://learn.microsoft.com/en-us/microsoftteams/facilitator-teams))
- **Agenda:**
  - It reads the agenda from the invite or the notes and posts it to the meeting chat. If there's none, it asks people to set meeting goals.
  - It shows an agenda timer on stage, ticks off topics at intervals, and gives midway and wrap-up nudges.
  - It warns when the meeting overruns and helps schedule a follow-up.
- **Live notes:** AI notes that everyone can edit together, built from the transcript. They "start a few minutes later," not immediately.
- **Tasks:** it captures tasks into Notes; "Accept to sync" pushes them to Planner. In chat it creates, edits and assigns tasks ("@Facilitator assign … to Alex, due Friday"). Planner sync is in **public preview**.
- **Questions:** when @mentioned in the meeting chat, it gives catch-up summaries and answers questions about the meeting, the chat, shared files or the web.
- **More:** it summarises decisions and open questions, @mentions absent people who were referenced several times, and generates Word documents.
- **Who sees it:** when someone prompts Facilitator, everyone in the meeting sees the prompt and its answer. "Any meeting participant (excluding external participants) can see all real-time updates."
- **Turning it on:**
  - When scheduling: Options > Copilot and other AI > Facilitator.
  - During the meeting: More actions > Turn on Facilitator. Only organisers or presenters on web or desktop can do this.
  - It needs a Copilot licence. Unlicensed people can see its notes and answers but can't prompt it.
- **Governance:**
  - It's allowed by default, managed as a Teams app (app permission policies), and needs Loop turned on.
  - The tenant-wide notes setting is `IsCollabMeetingNotesFluidEnabled`.
  - Its notes aren't collected automatically for eDiscovery and don't inherit the meeting's sensitivity label.
  - It can't read encrypted or sensitivity-labelled content.
- **Limits:**
  - Scheduled meetings only: not channel meetings, instant meetings or calls, and not 1:1, group or external chats.
  - To ask about a meeting after it ends, transcription must have been on.
- **After the meeting:** notes are in the meeting chat under Recap > Notes, and an "AI summary" tab summarises the whole transcript.

**Recording and transcription: who and how attendees are told**
- **Who can start:** the organiser and people from the same organisation. Guests, people from other organisations and anonymous users can't. Only one recording runs at a time. [Support: Start, stop, find recordings](https://support.microsoft.com/en-us/teams/meetings/start-stop-and-find-meeting-recordings-in-microsoft-teams)
- **Per meeting (Premium or Copilot):** "Who can record and transcribe" can be set to organisers and co-organisers; those plus presenters; or no one. [Learn: Recording and transcription overview](https://learn.microsoft.com/en-us/microsoftteams/recording-transcription-overview)
- **Banner:** every participant sees a notification when recording or transcription starts. An audio announcement is off by default (`-RecordingAndTranscriptionAudioNotification`); dial-in callers always hear it.
- **Custom notice:** admins can add their own notice text of up to 200 characters.
- **Explicit consent** (`Set-CsTeamsMeetingPolicy -ExplicitRecordingConsent Enabled`): participants must agree before they can unmute or share video. If they decline, they stay view-only. [Learn: Teams recording policy](https://learn.microsoft.com/en-us/microsoftteams/teams-recording-policy)
- **Transcription:** same pattern as recording. External people can view the live transcript but can't start it. If the organiser's policy forbids transcription, nobody in the meeting has the button. [Support: Live transcripts](https://support.microsoft.com/en-us/teams/meetings/start-stop-and-download-live-transcripts-in-microsoft-teams-meetings)

**Scheduled meetings with a chat before and after** ([Support: Chat in meetings](https://support.microsoft.com/en-us/teams/meetings/chat-in-microsoft-teams-meetings), [Learn: Manage meeting chat](https://learn.microsoft.com/en-us/microsoftteams/manage-meeting-chat))
- Each scheduled meeting has its own chat. Invitees can post before the meeting (Calendar > Chat with participants), during it and after it.
- **Recurring meetings:** the chat carries on from one meeting to the next.
- **The recap lives in this chat** (Recap tab), so the chat is the meeting's home.
- **Organiser options:** chat anytime, in-meeting only, or off.
- **Admin policy:** `MeetingChatEnabledType`, including "in-meeting only".
- **Who keeps the chat afterwards:** external and anonymous attendees, and people a meeting was forwarded to, lose it after the meeting.
- **Large invites:** contact lists of more than 150 people get the chat during the meeting only.

---

## 3. Zoom AI (formerly "AI Companion") and Google Meet "Take notes for me"

**Zoom**
- **Name:** Zoom retired the "AI Companion" name on 22 June 2026; the features are now called "Zoom AI". **[from a Zoom support page cited in search; not opened]**
- **Meeting summary** ([KB0058013](https://support.zoom.com/hc/en/article?id=zm_kb&sysparm_article=KB0058013), [KB0057960 settings](https://support.zoom.com/hc/en/article?id=zm_kb&sysparm_article=KB0057960)):
  - **Who starts it:** only the host or a co-host, from the Zoom AI icon (tick Meeting summary, and optionally Generate transcript, then Start). It can also start automatically, without the host present.
  - **Participants:** can click "Ask host to start Zoom AI".
  - **Indicator:** "Participants will see the diamond change color." Hovering over the sparkle icon shows which AI features are on and whether a transcript is being made. [Zoom AI whitepaper: transparency](https://library.zoom.com/ai/ai-whitepaper/user-transparency-and-notice)
  - **Where it goes:**
    - an email to the host, and to participants if the host shares it
    - the meeting's continuous group chat, if chat before and after meetings is allowed
    - Zoom Hub and the web portal (Summaries)
    - The host chooses who gets it: only the host; the host plus internal invitees; or all invitees.
  - **Contents:** quick recap, summary and **next steps** ([CU Boulder guide](https://oit.colorado.edu/services/conferencing-services/web-conferencing-zoom/help/ai-companion)). Next steps can become suggested Zoom Tasks **[third-party: [Scribbl](https://scribbl.co/post/zoom-ai-companion)]**.
  - **Plans:** paid Workplace Pro and above; not in breakout rooms.
- **"Catch me up" (meeting questions)** ([KB0057748](https://support.zoom.com/hc/en/article?id=zm_kb&sysparm_article=KB0057748), [KB0057749 admin](https://support.zoom.com/hc/en/article?id=zm_kb&sysparm_article=KB0057749)):
  - A private side panel with preset questions: "Catch me up", "Was my name mentioned?" and "What are the action items?". Free-form questions work too.
  - Only the host can start or stop it. Asking works on desktop only.
  - It answers only from what was said while Zoom AI was on.
  - Admins choose who may ask, for example "All participants only from when they join", which limits latecomers to what was said after they joined.

**Google Meet "Take notes for me" (Gemini)** ([Meet Help 14754931](https://support.google.com/meet/answer/14754931?hl=en&co=GENIE.Platform%3DDesktop), [launch post, Aug 2024](https://workspaceupdates.googleblog.com/2024/08/take-notes-for-me-google-meet-gemini.html), [Calendar and Meet settings](https://support.google.com/meet/answer/16909639?hl=en))
- **Starting it:** from the Calendar event (Video call options > Meeting records > "Take notes with Gemini") or in the call ("Take notes for me" > Start taking notes). It can be set to start automatically.
- **Who starts or stops it:** the organiser and internal participants. With host controls on, only hosts and co-hosts.
- **Indicator:** "Meet informs all meeting participants that notes are being taken and the pencil icon appears on all participants' screens." Clicking the pencil shows the notes so far.
- **Explicit consent:** admins can require it before Take notes, Record or Transcribe; it's **off by default**. Admins can also add policy text on the pre-join screen.
- **Late joiners:** "If you join late, catch up during the meeting with 'Summary so far'". This works on web only, not in the mobile apps.
- **Where notes go:**
  - a Google Doc in the **organiser's Drive** ("Google Meet" folder), attached to the Calendar event
  - an email with the recap shortly after the meeting
  - Hosts choose who gets it: all invited guests; internal invited guests; or hosts and co-hosts only. "Invited" means on the invite, not who actually attended.
- **The Doc:**
  - "Quick notes" and "Full notes" tabs, with Summary, **Next steps** and Details sections
  - suggested next steps can be edited and assigned (Feb 2025) **[third-party]**
  - one language at a time, 25 languages
  - recommended meeting length 15 minutes to 8 hours
- **Also works for:** in-person meetings and calls in other apps (Zoom or Teams, captured from a Chrome tab). [Help 17020724](https://support.google.com/meet/answer/17020724?hl=en&co=GENIE.Platform%3DDesktop)
- **Plans:** eligible Workspace editions or Google AI Pro/Ultra. It's the organiser's licence that counts.

---

## 4. Discord

- **Voice channels:**
  - Always-on rooms: you click a channel to join, and there's nothing to "start".
  - Voice-only has no hard cap. Admins can set a per-channel `user_limit` of up to 99. [Developer docs: Channel](https://discord.com/developers/docs/resources/channel)
  - With any camera on, a voice channel is capped at **25 people** (the cap covers everyone in the channel). [Video Calls](https://support.discord.com/hc/en-us/articles/360041721052-Video-Calls)
- **Go Live (screen or app stream inside a voice channel):** any number of people can stream, but each stream has at most **50 viewers**. 720p60, or 1080p60 on higher boost levels. [Go Live and Screen Share](https://support.discord.com/hc/en-us/articles/360040816151-Go-Live-and-Screen-Share)
- **Stage channels** ([Stage Channels FAQ](https://support.discord.com/hc/en-us/articles/1500005513722-Stage-Channels-FAQ)):
  - Speakers and an audience, with raised hands and moderators who invite people up to speak.
  - Community servers only.
  - Up to **10,000** listeners, unlimited audio speakers, and 1 Go Live plus up to 5 videos at a time.
  - With video, the audience is capped at 50 on an unboosted server (150 at boost level 2, 300 at level 3).
- **Scheduled events** ([Scheduled Events](https://support.discord.com/hc/en-us/articles/4409494125719-Scheduled-Events), [Developer docs: Guild Scheduled Event](https://docs.discord.com/developers/resources/guild-scheduled-event)):
  1. **Create:** server menu > Create Event (needs the Create Events permission). Pick a voice channel, a stage channel, or "Somewhere Else" (a link or place). Set a topic, start time, description and cover image; events can repeat.
  2. **RSVP:** members press **Interested**. That signs them up for a notification when the event goes live. The API returns `user_count` and a list of who's interested.
  3. **Start:** the host goes to Events > … > **Start Event**, which notifies everyone who's interested. External events start automatically at their time. Voice and stage events end a few minutes after the last person leaves.
  4. **Not started:** events that don't start are removed automatically after a while. The help article says 1 hour in one place and 8 hours in another; the API docs say "a few hours".
  - **Limit:** 100 scheduled events per server at once.

---

## 5. LiveKit self-hosting

**Running it in production** ([Deployment](https://docs.livekit.io/home/self-hosting/deployment/), [Ports and firewall](https://docs.livekit.io/home/self-hosting/ports-firewall/))
- **Domain and certificate:**
  - A real domain and a CA-issued certificate ("self-signed certs do not work").
  - Signalling is `wss://` on port 7880, with TLS terminated by a load balancer or reverse proxy.
  - **TURN/TLS needs a second domain and certificate.**
- **Ports:**
  - 7880/tcp: API and WebSocket
  - 7881/tcp: ICE over TCP
  - 50000–60000/udp: media (each participant uses two ports; or one muxed port, `rtc.udp_port`, usually 7882)
  - 3478/udp: TURN/UDP
  - 5349 or 443: TURN/TLS
  - Media can't go through an HTTP proxy.
  - Set `use_external_ip: true` on cloud VMs.
- **Embedded TURN:**
  - Turned on in config (`turn.enabled`, `domain`, `tls_port`, `cert_file`/`key_file`).
  - Only clients that already have a signalling connection can use it.
  - Without a layer-4 load balancer, `turn.tls_port` must be 443, because that's the port advertised to clients.
  - TURN/TLS on 443 is what gets through corporate firewalls.
- **Redis:** "recommended for production" in the docs. **It's needed for more than one node** (room-to-node routing and messaging between nodes), and **Egress and Ingress need it regardless** (below). A single node can run without it. [Third-party guide confirming single-node without Redis](https://sheerbit.com/self-hosted-livekit-complete-deployment-guide/)
- **Hardware and network:** compute-optimised CPUs, ideally 10 Gbps networking; Docker with host networking.
- **One room, one node:** a room lives on a single node, so you scale by spreading rooms across nodes.

**Single-VM generator** ([Deploy to a VM](https://docs.livekit.io/home/self-hosting/vm/))
1. On your own machine, run `docker pull livekit/generate` and then `docker run --rm -it -v$PWD:/output livekit/generate`. It asks for the domain and TURN domain, and optionally adds Egress and Ingress.
2. It writes a folder containing:
   - `caddy.yaml` (automatic TLS through Let's Encrypt or ZeroSSL, including the TURN certificate)
   - `docker-compose.yaml`
   - `livekit.yaml`
   - `redis.conf`
   - `init_script.sh` or a `cloud_init.*.yaml`
3. Paste the cloud-init file into the VM's user data, or copy the script over and run `sudo ./init_script.sh`. Either way, it installs Docker, puts the files in `/opt/livekit`, and adds a `livekit-docker` systemd service.
4. Point DNS for both domains at the VM. Caddy can't get certificates until it does.
5. Open 80, 443/tcp, 443/udp, 7881/tcp, 3478/udp and 50000–60000/udp (plus 1935 and 7885/udp for Ingress).
- The `livekit-server generate-keys` subcommand only makes API key pairs; the config generator is the `livekit/generate` image above.

**Capacity per participant** ([Benchmarks](https://docs.livekit.io/home/self-hosting/benchmark/), one 16-core c2-standard-16 node)
- **Audio only:** 10 publishers and 3,000 subscribers at about 80% CPU.
- **Video meeting (720p):** 150 publishers and 150 subscribers at about 85% CPU, 50 MB/s in and 93 MB/s out.
- **Livestream:** 1 publisher and 3,000 subscribers at about 92% CPU.
- **Rule of thumb [my inference]:** a small team call of 5 to 20 people is trivial for 2 to 4 vCPUs. What limits you is bandwidth: about 1–2 Mbps down for each video stream you subscribe to, and about 30–50 kbps for each audio stream.

**Egress (recording)** ([Self-hosting Egress](https://docs.livekit.io/home/self-hosting/egress/), [Egress overview](https://docs.livekit.io/home/egress/overview/))
- **A separate service** (`livekit/egress`). **Redis is required**, and it must be the same Redis the server uses (it's the job queue).
- **Room composite** (now `StartEgress` with a template source) renders a layout in **headless Chrome**, takes 2 to 6 CPUs, and each instance records one room at a time. The docs recommend at least 4 CPUs and 4 GB per instance.
- **Web egress** also uses Chrome.
- **Track egress** doesn't transcode, so "hundreds" of track jobs fit on one instance.
- **Participant and track composite** egress cover one person or chosen tracks.
- **Outputs:** MP4, HLS, or RTMP to S3, Azure or GCS (or a local volume).
- **Auto egress:** set on `CreateRoom`, it records the room from its start.
- Chrome's sandbox is off by default in Docker, or on with a seccomp profile.

**Agents framework** ([Agents intro](https://docs.livekit.io/agents/), [Dispatch](https://docs.livekit.io/agents/server/agent-dispatch/), [Custom deployment](https://docs.livekit.io/agents/ops/deployment/custom/))
- **What it is:** an Apache-2.0 framework in **Python and Node.js**.
- **How an agent joins a room:**
  - An agent server (the old "worker") opens an **outbound** WebSocket to the LiveKit server, using `LIVEKIT_URL`, `LIVEKIT_API_KEY` and `LIVEKIT_API_SECRET`, and registers. It needs no inbound ports.
  - When it's dispatched, it starts a **job subprocess that joins the room as an ordinary participant**.
  - **Explicit dispatch is recommended:** set `agent_name`, then dispatch with `AgentDispatchService.CreateDispatch(room, agent_name, metadata)` or through `RoomConfiguration.agents` in a participant's token (that only works when the room is created). Metadata can be up to 512 KiB.
  - Without `agent_name`, an agent joins every new room automatically.
  - Dispatch takes under 150 ms; jobs go round-robin to agent servers below their load threshold.
- **Self-hosting works:** "either self hosted or LiveKit Cloud."
  - Sizing: **4 cores and 8 GB per agent server, for 10–25 concurrent sessions**.
  - Cloud-only extras: LiveKit Inference (models with no API keys), managed deployment, and the observability dashboard.
  - The `agent_job_*` webhooks are **LiveKit Cloud only**.
- **Pipeline:** STT → LLM → TTS (or a realtime speech model), with VAD (Silero bundled), interruptions and turn detection.
- **Plugins** cover most providers (Deepgram, OpenAI, Cartesia, ElevenLabs, Google, Azure and others).
- **Local models through OpenAI-compatible endpoints:**
  - Kokoro TTS through Kokoro-FastAPI and `openai.TTS(base_url=…)`, officially documented. [Kokoro TTS plugin guide](https://docs.livekit.io/agents/models/tts/kokoro/)
  - Whisper STT through a faster-whisper or Speaches server with `openai.STT(base_url=…)`. **[community pattern; no official Whisper plugin found]**
- **Turn detection** ([Turn detector](https://docs.livekit.io/agents/build/turns/turn-detector/)):
  - Self-hosted agents use **`v1-mini` by default**: it runs locally on CPU (about 310–340 MB of RAM), is "free to use in any context" under the LiveKit Model License, and uses audio only.
  - The full multimodal `v1` runs on LiveKit Inference, so it needs a Cloud key and is billed past an allowance.
  - Other options: VAD only; the STT's own endpointing (`turn_detection="stt"`); or a realtime model's server-side turn detection.

**End-to-end encryption** ([Encryption overview](https://docs.livekit.io/transport/encryption/), [E2EE with agents](https://docs.livekit.io/transport/encryption/agents/), [LiveKit security overview](https://livekit.com/security/overview))
- **How it works:**
  - The SDK encrypts media frames (and data, through the `encryption` room option) with a key only the participants hold, so the server sees opaque bytes.
  - The key provider can be shared or custom (per-participant keys, rotation).
  - **You distribute the keys:** "LiveKit does not (and cannot) store or transport encryption keys."
  - Signalling and API calls stay readable by the server.
- **What it rules out:**
  - **Server-side Egress can't record anything usable**, because it only receives encrypted frames.
  - Server-side transcription, and agents, work only if you **hand the agent the key**: `ctx.connect(e2ee=…)` before `AgentSession.start`. Without the key, the agent joins but hears nothing (see [agents#5231](https://github.com/livekit/agents/issues/5231)).
  - SIP has no E2EE.
  - Multi-codec simulcast fallback is disabled. **[third-party: [waddle#1494](https://github.com/waddle-social/waddle/issues/1494)]**
- **Recording an encrypted room:** the only way is a key-holding participant, such as an agent, that records. That is **[unconfirmed]** as a supported Egress mode.

**Webhooks** ([Webhooks](https://docs.livekit.io/home/server/webhooks/))
- **Config:** `webhook: { api_key: <one of your keys>, urls: [https://cowork/…] }` in `livekit.yaml`.
- **Requests:** a POST with `Content-Type: application/webhook+json`. The `Authorization` header holds a JWT signed with that key, which carries a **sha256 of the body**. The server SDKs' `WebhookReceiver` verifies it (on .NET you'd verify the HS256 JWT and the body hash by hand).
- **Events:**
  - `room_started` and `room_finished`
  - `participant_joined` (when the media is active), `participant_left` and `participant_connection_aborted`
  - `track_published` and `track_unpublished`
  - `egress_started`, `egress_updated` and `egress_ended` (with `egressInfo`, including file results)
  - `ingress_*`
  - Each event has an `id` and `createdAt`.
- **Delivery:** "no guarantees around delivery". Several attempts are made, in order. So treat the webhooks as hints and reconcile with `ListParticipants` or `ListRooms`. **[my recommendation]**

---

## 6. Without an SFU, and other SFUs

- **Mesh (each browser connects to every other):**
  - Every sender uploads N−1 copies of its stream and runs an encoder per viewer, so upload bandwidth runs out first.
  - Older BlogGeek guidance gives "4–6 participants" for video at most; the current advice is "three participants equals an SFU". Audio-only tolerates a few more. Some vendors have reached 6–8; nobody does 10. [BlogGeek: mesh glossary](https://bloggeek.me/webrtcglossary/mesh/), [What is P2P mesh and why it can't scale](https://bloggeek.me/webrtc-p2p-mesh/), [SFU glossary](https://bloggeek.me/webrtcglossary/sfu/), [How many users can fit in a WebRTC call](https://bloggeek.me/how-many-users-webrtc-call/)
  - **Mesh still needs TURN.** STUN alone fails behind symmetric NATs and strict corporate firewalls, which is roughly **10–25% of sessions**. callstats.io data showed 22% of conferences used a relay; Chrome usage data is about 20%. All of these are vendor figures. [Fora Soft: STUN, TURN and ICE](https://www.forasoft.com/learn/video-streaming/articles-streaming/nat-stun-turn-ice-webrtc), [Convay on TURN](https://blog.convay.com/what-is-turn-in-webrtc-the-server-that-decides-your-bandwidth-bill/)
  - So mesh doesn't save you a server: you still run coturn, and you lose server-side recording, agents and webhooks.
- **Other self-hostable SFUs** ([Fora Soft SFU comparison 2026](https://www.forasoft.com/learn/video-streaming/articles-streaming/sfu-comparison-mediasoup-janus-livekit-jitsi-pion)):
  - **mediasoup:** a C++ media engine driven from a Node.js (or Rust) library, ISC licence. It's a toolkit: you build the signalling and the app yourself. BigBlueButton uses it. [mediasoup.org](https://mediasoup.org/)
  - **Janus:** a C WebRTC gateway with plugins (VideoRoom SFU, SIP, streaming, AudioBridge mixer), **GPLv3**. Nextcloud Talk's high-performance backend uses it. [janus.conf.meetecho.com](https://janus.conf.meetecho.com/)
  - **Jitsi (Videobridge, Jicofo, Prosody, Jitsi Meet):** Apache 2.0, a complete meeting app rather than a building block. It's heavier, with XMPP signalling, and has E2EE in Chromium browsers. [jitsi.org](https://jitsi.org/) / [Self-hosting guide](https://jitsi.github.io/handbook/docs/devops-guide/)

---

## 7. Running speech-to-text and text-to-speech locally

- **whisper.cpp:**
  - C/C++, CPU-first, with Metal, CUDA, Vulkan and OpenVINO back ends.
  - The `whisper-stream` example samples the microphone every 0.5 s, for example `--step 500 --length 5000`, with a sliding-window VAD mode (`--step 0 -vth 0.6`).
  - The README calls it "a naive example". [whisper.cpp stream example](https://github.com/ggml-org/whisper.cpp/tree/master/examples/stream)
- **faster-whisper (CTranslate2):**
  - The README benchmark for the `small` model on an i7-12700K (8 threads) is 1m42s with int8 versus 2m05s for whisper.cpp fp32, so both run far faster than real time on a desktop CPU. [SYSTRAN/faster-whisper](https://github.com/SYSTRAN/faster-whisper)
  - The README doesn't state the clip length for the current table; the older table used 13 minutes of audio. **[unconfirmed]**
- **Streaming latency:**
  - **Whisper-Streaming (ÚFAL, LocalAgreement-2)** averages **3.3 s** latency for English, measured on an A40 GPU. [arXiv 2307.14743](https://arxiv.org/abs/2307.14743), [ufal/whisper_streaming](https://github.com/ufal/whisper_streaming)
  - A 2025 paper finds it **doesn't reach real time with Whisper medium on CPU, even with int8**. [arXiv 2506.12154](https://arxiv.org/pdf/2506.12154)
- **WhisperLive (Collabora):**
  - An MIT-licensed WebSocket server with faster-whisper (CPU or GPU), TensorRT-LLM or OpenVINO back ends; run it with `python3 run_server.py --backend faster_whisper`.
  - It has no published CPU latency figures. [collabora/WhisperLive](https://github.com/collabora/WhisperLive)
- **Can a CPU do live captions?** Feasible with tiny, base or small models (int8) on a few modern cores for one or two streams. Expect about 1–3 s for partial words and 2–4 s for settled text, with worse accuracy than medium or large models. One person reported the tiny model handling a 5 s chunk in 2–3 s on a shared single vCPU ([blog](https://www.avinashgosavi.com/post/live-audio-transcription-whisper/)). Medium or large models, or many simultaneous streams, need a GPU. **[my synthesis from the sources above]**
- **Piper:**
  - A fast local neural TTS from the Open Home Foundation (Home Assistant's default voice). It now lives in `OHF-Voice/piper1-gpl` under **GPL-3.0**; the old rhasspy repo was MIT and is archived.
  - Each voice has its own licence. A Raspberry Pi 5 speaks a medium voice in real time.
  - [piper1-gpl](https://github.com/OHF-Voice/piper1-gpl)
- **Kokoro-82M:**
  - **Apache 2.0** code and weights, about 330 MB, fast on CPU, 54 voices in 8 languages (v1.0).
  - Its OpenAI-compatible server, Kokoro-FastAPI, plugs into LiveKit Agents.
  - [hexgrad/Kokoro-82M](https://huggingface.co/hexgrad/Kokoro-82M), [LiveKit Kokoro guide](https://docs.livekit.io/agents/models/tts/kokoro/)

---

## 8. Recording consent

- **US all-party consent states:**
  - About 10–12 states require everyone's consent: California, Florida, Illinois, Maryland, Massachusetts, Montana, Nevada, New Hampshire, Pennsylvania and Washington, with Connecticut, Delaware, Michigan and Oregon disputed or partial. Federal law and most states are one-party.
  - Courts have applied the stricter state's law to calls across state lines (*Kearney v. Salomon Smith Barney*, California, 2006).
  - [Digital Media Law Project: state recording laws](http://www.dmlp.org/book/export/html/1289)
- **California Penal Code § 632:**
  - It is a crime to record a confidential communication "without the consent of all parties". The fine is up to $2,500 per violation, the recording is inadmissible, and § 637.2 adds civil damages.
  - A person "known by all parties … to be … recording" is excluded. That is exactly what a visible banner provides.
  - [leginfo: Penal Code § 632](https://leginfo.legislature.ca.gov/faces/codes_displaySection.xhtml?lawCode=PEN&sectionNum=632)
- **UK and EU GDPR:**
  - Recording a call needs a lawful basis (often legitimate interests, not consent), and you must tell people **before** recording why, for what, and for how long.
  - Employers should be wary of relying on consent because of the power imbalance.
  - The ICO says to consider "less privacy intrusive methods, such as audio only calls," and that people in online meetings need "appropriate choice and control".
  - [ICO: video surveillance guidance, online meetings section](https://ico.org.uk/for-organisations/uk-gdpr-guidance-and-resources/cctv-and-video-surveillance/guidance-on-video-surveillance-including-cctv/how-can-we-comply-with-the-data-protection-principles-when-using-surveillance-systems/), [ICO: monitoring workers](https://ico.org.uk/for-organisations/uk-gdpr-guidance-and-resources/employment/monitoring-workers/specific-data-protection-considerations-for-different-ways-or-methods-of-monitoring-workers)
- **Why products work the way they do:**
  - All-party consent plus GDPR's transparency rules mean the safe default everywhere is: **nothing recorded or transcribed until someone deliberately presses a control; everyone present sees a persistent indicator and is told when it starts or stops; anyone can stop it** (Slack, Meet); **and admins can require explicit consent before someone can speak** (Teams, Meet).
  - Every product above follows this pattern: Slack's notes are off by default with "everyone notified", Zoom's diamond, Meet's pencil, Teams' banner and optional consent prompt.
  - **[my synthesis]**
