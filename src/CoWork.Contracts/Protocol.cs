namespace CoWork.Contracts;

// What the server and a runner say to each other. One runner connection serves one agent.

public record EnrolRequest(string Code, string Host);
public record EnrolResponse(long AgentId, string Handle, string Token);

/// <summary>Server → runner: deliver one message to the agent's session for a thread.</summary>
public record DeliverMessage(
    long DeliveryId, long ThreadId, long AgentId, string Handle,
    string Instructions, string[] HarnessCommand, string Workspace,
    string Text,
    bool RecordToolOutput = false,    // the agent's switch "Record full tool output": only then does the runner send a tool's output text
    long? ProjectId = null,           // the thread's channel is in this project: the harness keeps its data for it apart (a data folder per agent and project)
    ThreadWorkspace? ThreadWorkspace = null,    // where the thread works, when its channel is in a project; else `Workspace` (the agent's own folder)
    string? SetupCommand = null,                // a sandbox: the project's setup command, run once per thread before the first prompt
    ToolServer[]? ToolServers = null,           // a sandbox: the project's outside tools, each an MCP server of its own on the server (added later: a runner from before ignores them)
    AttachedFile[]? Files = null,               // files sent with the message: the runner fetches each into the workspace's attachments/ (added later: a runner from before ignores them)
    string? Memory = null);                     // what the harness session starts with (Agents' memory), for its first prompt beside the instructions; never written to the workspace (added later: a runner from before ignores it)

/// <summary>A file sent with a message to an agent (everyday conversation, slice 10): the runner fetches it with its own credential from
/// GET /api/runner/files/{Id} (with the thread in X-Cowork-Thread) and writes it to attachments/{Name} in the thread's workspace.</summary>
public record AttachedFile(string Id, string Name, long Size);

/// <summary>One outside tool for a harness session, beside CoWork's own tools: an MCP server on the CoWork server (its tool gateway, one per
/// connection) at <see cref="Path"/>, reached the way CoWork's tools are, with the same credential (a sandbox's, which the pool replaces with
/// its thread token). <see cref="Name"/> is what the harness calls it (its tools are named after it).</summary>
public record ToolServer(string Name, string Path);

/// <summary>Where a thread in a project works. Kind: repository (cloned once per agent and repository, a worktree per thread on
/// <see cref="Branch"/>), folder (a git folder gets a worktree too; any other folder is used as it is), none (an empty folder per thread).</summary>
public record ThreadWorkspace(
    long? WorkspaceId, string Name, string Kind,
    string? Url, string? BaseBranch,   // repository: what to clone and the project's branch (nobody pushes to it)
    string? Path,                      // folder: where it is on the runner's machine
    string Branch);                    // the thread's own branch: cowork/<thread-slug>

/// <summary>Runner → server: what the agent is doing in a thread.</summary>
public record StreamEvent(
    long ThreadId,
    string Kind,            // text | toolStart | toolUpdate | toolEnd | turnEnded | error | workspace
    string? Text = null,    // text delta, or the error message
    string? ToolId = null,
    string? Title = null,
    string? ToolKind = null,
    string? Status = null,
    long? OutputBytes = null,       // toolEnd: how much the tool printed, and its SHA-256 (always sent)
    string? OutputSha256 = null,
    string? Output = null,          // toolEnd: the text itself, only when the agent records full tool output
    long? WorkspaceId = null);      // workspace: the project workspace it prepared (Status = worktree | folder | scratch | agent, Title = branch, Text = where)

public record PermissionOption(string Id, string Name, string Kind);
public record PermissionRequestMsg(long ThreadId, string RequestId, string Title, PermissionOption[] Options);
public record PermissionAnswerMsg(string RequestId, string? OptionId);   // null = deny / cancelled

/// <summary>Server → runner, "StopTurn": whoever answers for the agent stopped its turn in this thread (a 🛑; everyday conversation, slice 2).
/// The runner cancels the thread's harness session (ACP session/cancel); the turn then ends as any turn does. A runner that doesn't know this
/// message ignores it, and the turn runs to its end.</summary>
public record StopTurn(long ThreadId);

/// <summary>Server → runner, "EndThread" (thread archive, slice 6; the runner link's version 4, <see cref="WorkspaceView.Version"/>): the thread is
/// archived, so a personal agent's runner ends the thread's harness session (ACP session/cancel first if a turn somehow runs, then session/close
/// when the harness can), forgets it in its session store so it is never session/loaded again, stops the harness process if no other thread uses
/// it, and removes the thread's worktree: the branch is kept if it has commits not on its base and deleted if not; a worktree with changes not
/// committed is kept whole, as a sandbox's volume is. It finds the workspace the way <see cref="ReadWorkspaceChanges"/> does, after a restart too.
/// Then it answers with <see cref="Contracts.HarnessSessionEnded"/>. Never sent into a sandbox (archiving deletes its volume). A runner from before
/// has no handler and ignores it; it's sent again each time the runner connects until it answers. With <see cref="KeepWorkspace"/> (a thread
/// that continues it works on its branch, Continue in a new thread) only the harness session ends: the worktree and the branch stay, and
/// <see cref="ThreadWorkspace"/> is null, so a runner from before KeepWorkspace, which ignores it, has nothing to remove. Either way the runner
/// never removes a worktree that another live harness session of its works in.</summary>
public record EndThread(long ThreadId, long? ProjectId = null, ThreadWorkspace? ThreadWorkspace = null, string? AgentFolder = null, string? BaseBranch = null,
    bool KeepWorkspace = false);

/// <summary>Runner → server, "HarnessSessionEnded": the runner's answer to <see cref="EndThread"/>. <see cref="Worktree"/> says what became of the
/// thread's workspace: <c>removed</c>, <c>kept</c> (it has changes not committed) or <c>none</c> (nothing of the thread's own to remove: a plain
/// folder or the agent folder is used as it is, or it was gone already). <see cref="Branch"/> is the thread's branch and <see cref="BranchKept"/>
/// whether it stays; <see cref="Reason"/> says why it was kept, in words people read.</summary>
public record HarnessSessionEnded(long ThreadId, string Worktree, string? Branch = null, bool BranchKept = false, string? Reason = null);

/// <summary>The names of <see cref="Contracts.EndThread"/> (server → runner) and its answer <see cref="Contracts.HarnessSessionEnded"/> (a runner hub method).</summary>
public static class ThreadEnd
{
    public const string EndThread = "EndThread", HarnessSessionEnded = "HarnessSessionEnded";
    /// <summary>What became of a thread's workspace (<see cref="Contracts.HarnessSessionEnded.Worktree"/>).</summary>
    public const string Removed = "removed", Kept = "kept", None = "none";
}

public static class StreamKinds
{
    public const string Text = "text", ToolStart = "toolStart", ToolEnd = "toolEnd", ToolUpdate = "toolUpdate", TurnEnded = "turnEnded", Error = "error", Workspace = "workspace";
}

// ---- pools and sandboxes ------------------------------------------------------------------------------------------
// A pool is a runner in pool mode: it serves no agent itself. It enrols with a one-time code, and its token may only receive the commands
// below and report state. The commands take the shape of Agent Substrate's actor API (create, resume, suspend, delete; network rules and
// credential references as data), so another provider is a translation, not a redesign.

public record PoolEnrolRequest(string Code, string Host, int Slots, long MemoryMb);
/// <param name="ServerId">The server's own id: with the pool's id it makes the names and labels of what the pool creates unique to this server.</param>
public record PoolEnrolResponse(long PoolId, string Name, string Token, string? ServerId = null);

/// <summary>Pool → server when it connects: how much room it has and which sandboxes it is running now (by id).</summary>
/// <param name="Runtime">The OCI runtime its sandboxes run on: <c>runsc</c> (gVisor, the podman pool's default), <c>crun</c>, or another the
/// pool's admin chose. Added later: a pool from before sends none, and a server from before ignores it.</param>
/// <param name="Version">Which build the pool is (<see cref="RunnerVersion.OfPool"/>), for Where agents run. Added later: a pool from before
/// sends none ("doesn't say its version"), and a server from before ignores it.</param>
/// <param name="Protocol">Which <see cref="PoolProtocol.Version"/> it speaks. Added later: a pool from before sends none (1), and a server from
/// before ignores it.</param>
public record PoolHello(int Slots, long MemoryMb, string[] Running, string? Runtime = null, RunnerVersion? Version = null, int? Protocol = null);

/// <summary>The pool protocol's version. A server uses what a version adds only with a pool that says it speaks it in its <see cref="PoolHello"/>;
/// with an older pool it does as before.</summary>
public static class PoolProtocol
{
    /// <summary>1: everything before versions. 2: <see cref="SandboxWorkspace.ContinuesFrom"/> (a new volume starts its branch from an archived
    /// thread's kept volume) and <see cref="DeleteSandbox.CommitsCopied"/>.</summary>
    public const int Version = 2;
    /// <summary>What a pool that says no version speaks.</summary>
    public const int Before = 1;
    /// <summary>The version that adds starting a branch from a kept volume.</summary>
    public const int ContinuesFromKeptVolume = 2;
}

/// <summary>What a sandbox starts from and runs: the team agent's image and harness, the model it asks the gateway for.</summary>
/// <param name="Profile">The agent's harness profile (<c>opencode-2.4.1</c>, <c>claude-code</c>, <c>own-image</c>): the runner inside points that
/// harness at the gateway its own way. Added later: a server from before sends none (OpenCode, as then), and a pool from before ignores it.</param>
/// <param name="GatewayApi">The gateway API the sandbox's harness speaks (<c>openai-chat</c>, <c>anthropic-messages</c>): the one the agent's model
/// provider serves. Added later, like <paramref name="Profile"/>: none means OpenAI's chat API.</param>
public record SandboxTemplate(string Image, string[] HarnessCommand, string? Model, string? Profile = null, string? GatewayApi = null);

/// <summary>The thread's workspace inside the sandbox: a repository is copied from the pool's mirror onto <see cref="Branch"/>.</summary>
/// <param name="ContinuesFrom">For a thread that continues an archived one (Continue in a new thread): the archived thread's sandbox on this
/// pool, whose volume was kept for its changes. Its <see cref="Branch"/> may exist only there (commits never pushed), so a new volume starts
/// the branch from that volume's when the pool still has it. Sent only to a pool that speaks <see cref="PoolProtocol.ContinuesFromKeptVolume"/>;
/// a pool from before ignores it (the branch then starts from the repository's, or from <see cref="BaseBranch"/>).</param>
public record SandboxWorkspace(string Kind, string? Name, string? Url, string? BaseBranch, string Branch, string? ContinuesFrom = null);    // Kind: repository | none

public record SandboxLimits(long MemoryMb, double? Cpus = null);

/// <summary>Network rules in the shape of Substrate's EgressPolicy: hosts a sandbox may reach and, for a host, headers the proxy replaces with a
/// secret it holds (the sandbox sends a placeholder). Round 1 carries them; enforcing them is the egress proxy's job.</summary>
public record EgressPolicy(EgressRule[] Rules);
public record EgressRule(string[] Hosts, ReplaceHeader[]? ReplaceHeaders = null);
public record ReplaceHeader(string Header, string? Prefix, string CredentialRef);

/// <summary>Create or resume one sandbox: the thread's container. <see cref="ThreadToken"/> is minted for this start only: the runner in the
/// container connects with it, and it is the sandbox's key to the model gateway. Ids say whose it is; the pool labels what it makes with them.</summary>
/// <param name="GitHosts">The repository hosts the company's connections serve (github.com): git to them goes through CoWork's git proxy, so
/// the sandbox holds no repository credential. Added later: a server from before sends none, and a pool from before ignores it.</param>
public record SandboxSpec(
    string SandboxId, long ThreadId, long AgentId, string Handle, long? ProjectId,
    SandboxTemplate Template, SandboxWorkspace Workspace, SandboxLimits Limits, EgressPolicy Network,
    string ThreadToken, string[]? GitHosts = null);

public record CreateSandbox(SandboxSpec Spec);
public record ResumeSandbox(SandboxSpec Spec);
public record SuspendSandbox(string SandboxId);
/// <summary>Delete the sandbox's volume (the thread is done and its retention passed). With <see cref="KeepIfChanged"/> the pool first looks at the
/// thread's branch in the volume (with <see cref="Image"/>): changes to tracked files, or commits not on <see cref="BaseBranch"/>, keep it.</summary>
/// <param name="CommitsCopied">The branch's commits were copied into a continuing thread's volume (<see cref="SandboxWorkspace.ContinuesFrom"/>),
/// so with <see cref="KeepIfChanged"/> only changes not committed keep the volume. Sent only to a pool that speaks
/// <see cref="PoolProtocol.ContinuesFromKeptVolume"/>.</param>
public record DeleteSandbox(string SandboxId, bool KeepIfChanged = false, string? Image = null, string? BaseBranch = null, bool CommitsCopied = false);

/// <summary>Pool → server: a sandbox's state. <see cref="WorkspaceMs"/> and <see cref="ContainerMs"/>: how long preparing the volume and starting
/// the container took (for the thread's starting rows).</summary>
public record SandboxStateReport(string SandboxId, string State, string? Reason = null, long? WorkspaceMs = null, long? ContainerMs = null);

/// <summary>Server → pool: let the sandbox reach a host it was refused, for one connection or for the rest of the thread (someone allowed it).</summary>
public record AllowEgress(string SandboxId, string Host, bool Once);

/// <summary>Pool → server: the sandbox tried to reach a host that isn't on its list; the proxy refused it.</summary>
public record EgressRefusal(string SandboxId, string Host, int Port);

public static class SandboxStates
{
    public const string Suspended = "suspended", Resuming = "resuming", Running = "running", Suspending = "suspending", Failed = "failed", Deleted = "deleted", Kept = "kept";
}

/// <summary>Reasons a pool gives in <see cref="SandboxStateReport.Reason"/> that the server acts on. Any other reason is only shown.</summary>
public static class SandboxReasons
{
    /// <summary>A resume found no workspace (its volume was gone, e.g. the pool's machine was reinstalled), so the pool started the sandbox afresh.
    /// Sent with <see cref="SandboxStates.Running"/>; a server that doesn't know it shows the sandbox as resumed, as before.</summary>
    public const string WorkspaceGone = "workspace-gone";
}

// ---- artifacts (brief 9) ----------------------------------------------------------------------------------------------
/// <summary>Server → runner: the agent called <c>cowork_show</c>. Read <see cref="Path"/> in the thread's workspace (and, for a page, the folder it's
/// in) and upload it to <c>/api/runner/artifacts/{RequestId}</c> with the runner's token (a sandbox's: its thread token).</summary>
public record CollectArtifact(string RequestId, long ThreadId, string Path);

public static class ArtifactLimits
{
    /// <summary>At most this much per artifact version: the file and the files beside it.</summary>
    public const long MaxBytes = 25L * 1024 * 1024;
    public const int MaxFiles = 500;
}

// ---- the workspace view (pluggable canvas, slice 4) ---------------------------------------------------------------------
/// <summary>What the server may ask a thread's runner about the thread's workspace, for the built-in canvas kinds Changes and Preview. Each is
/// a hub invocation that the runner answers (SignalR client results), on the runner hub it is already connected to: a personal agent's runner
/// for its worktree, a sandbox's runner for its volume. A runner from before has no handler, so the server's call fails and it says the runner
/// needs updating. <see cref="Version"/> goes up when a request or an answer changes in a way an older side can't read.</summary>
public static class WorkspaceView
{
    /// <summary>1: ReadWorkspaceChanges (Changes). 2: OpenPreviewTunnel (Preview). 3: PreviewAct (Preview's actions: read, click, screenshot).
    /// 4: <see cref="Contracts.EndThread"/> (thread archive: an archived thread's harness session ends and its worktree goes).</summary>
    public const int Version = 4;
    /// <summary>Server → runner: <see cref="ReadWorkspaceChanges"/>, answered with <see cref="WorkspaceChanges"/>.</summary>
    public const string ReadChanges = "ReadWorkspaceChanges";
    /// <summary>Server → runner: <see cref="Contracts.OpenPreviewTunnel"/>, answered with <see cref="PreviewTunnelOpened"/>; then the runner opens
    /// the tunnel's WebSocket at <see cref="TunnelRoute"/>{TunnelId}.</summary>
    public const string OpenPreviewTunnel = "OpenPreviewTunnel";
    /// <summary>Server → runner: <see cref="Contracts.PreviewAct"/>, answered with <see cref="PreviewActed"/>. The runner drives a headless Chromium
    /// against the dev server in the thread's workspace (in a sandbox, the image's; on a person's machine, the Chrome or Chromium installed there).</summary>
    public const string PreviewAct = "PreviewAct";
    /// <summary>Where a runner opens a preview tunnel's WebSocket, with its token (a sandbox's through server.sock) and <c>X-Cowork-Thread</c>.</summary>
    public const string TunnelRoute = "/api/runner/tunnels/";

    /// <summary>At most this many changed files are listed; the rest are counted in <see cref="WorkspaceChanges.MoreFiles"/>.</summary>
    public const int MaxFiles = 300;
    /// <summary>One file's hunks are cut at this size (the file says so).</summary>
    public const int MaxPatchBytes = 64 * 1024;
    /// <summary>All the hunks of one answer together: files past it are listed with their counts and no hunks.</summary>
    public const int MaxTotalPatchBytes = 512 * 1024;
}

/// <summary>Server → runner: the thread's workspace's changes against its branch base. The runner finds the workspace it prepared for the
/// thread; after a restart it finds it again from <see cref="ThreadWorkspace"/> (and <see cref="ProjectId"/>, <see cref="AgentFolder"/>) the way
/// a delivery does, without making one. <see cref="BaseBranch"/> is the project's branch the thread's branch started from.</summary>
public record ReadWorkspaceChanges(long ThreadId, long? ProjectId, ThreadWorkspace? ThreadWorkspace, string? AgentFolder, string? BaseBranch, int Version = WorkspaceView.Version);

/// <summary>Runner → server: what changed in the workspace since its branch left its base: commits on the branch, edits not committed yet and
/// new files (what .gitignore ignores is left out). <see cref="Problem"/>, when set, says why there's nothing to compare (not a git
/// repository, no workspace yet), in words people read.</summary>
public record WorkspaceChanges(
    string? Branch, string? Base, WorkspaceFileChange[] Files, int Added, int Removed, int MoreFiles = 0, string? Problem = null);

/// <summary>One changed file: <see cref="Status"/> is added, modified, deleted or renamed (from <see cref="OldPath"/>). <see cref="Patch"/> is its
/// unified hunks (from the first <c>@@</c>), null for a binary file or one past the answer's size limit; <see cref="PatchCut"/> says it was cut.</summary>
public record WorkspaceFileChange(string Path, string Status, int Added, int Removed, string? OldPath = null, bool Binary = false, string? Patch = null, bool PatchCut = false);

/// <summary>Server → runner: open one TCP connection to a dev server on loopback <see cref="Port"/> in the thread's workspace, and carry it over
/// a WebSocket to the server (<see cref="WorkspaceView.TunnelRoute"/>{<see cref="TunnelId"/>}): one tunnel per connection, for the Preview
/// canvas. In a sandbox any loopback port is the thread's own; on a person's machine the runner relays a port only if the program listening on
/// it was started in the workspace (its working directory is inside it) or by the thread's harness. The workspace is found as for
/// <see cref="ReadWorkspaceChanges"/>.</summary>
public record OpenPreviewTunnel(string TunnelId, long ThreadId, int Port, long? ProjectId = null, ThreadWorkspace? ThreadWorkspace = null, string? AgentFolder = null, int Version = WorkspaceView.Version);

/// <summary>Runner → server: the connection to the dev server is open and its WebSocket follows; or why not, in words people read.</summary>
public record PreviewTunnelOpened(bool Ok, string? Problem = null);

/// <summary>Server → runner: one of Preview's actions on the dev server on <see cref="Port"/> in the thread's workspace, at <see cref="Path"/>, in a
/// fresh headless browser: <c>read</c> the page, <c>click</c> what <see cref="Target"/> names (a CSS selector, or the visible text of a link or
/// button) and read the page after, or take a <c>screenshot</c> (of the element <see cref="Target"/> names, or the viewport). The port is checked
/// as for <see cref="OpenPreviewTunnel"/>; the workspace is found as for <see cref="ReadWorkspaceChanges"/>.</summary>
public record PreviewAct(long ThreadId, int Port, string Path, string Action, string? Target = null, long? ProjectId = null, ThreadWorkspace? ThreadWorkspace = null,
    string? AgentFolder = null, int Version = WorkspaceView.Version);

/// <summary>Runner → server: what the page is, after the action: its title, its address, its visible text (cut at <see cref="PreviewActed.MaxText"/>),
/// its links and buttons; and for a screenshot, the PNG (base64, at most <see cref="PreviewActed.MaxPngBytes"/>). Or, when it didn't work, why, in
/// words people read.</summary>
public record PreviewActed(bool Ok, string? Problem = null, string? Title = null, string? Url = null, string? Text = null, PreviewControl[]? Controls = null,
    string? Png = null, int Status = 0)
{
    public const int MaxText = 20_000;
    public const int MaxControls = 60;
    public const int MaxPngBytes = 2 * 1024 * 1024;
}

/// <summary>A link or a button on the page, as an agent picks it: what it says, what it is, and a CSS selector that finds it.</summary>
public record PreviewControl(string Kind, string Text, string Selector, string? Href = null);
