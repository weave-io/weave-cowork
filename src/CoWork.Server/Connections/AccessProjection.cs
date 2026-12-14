namespace CoWork.Server;

/// <summary>
/// The inline projection of access (Connections): <c>task_access</c> is Access per task and Access waiting for an answer, one row per request,
/// from the access-{thread}-{agent} streams, the answers to their asks, ThreadResolved (the task is over) and ConnectionRemoved;
/// <c>standing_access</c> is Standing access, the repositories a project's leads picked, from Projects' WorkspaceAdded and WorkspaceRemoved.
/// </summary>
public sealed class AccessProjection : IInlineProjection
{
    public void Apply(ProjectionContext x, StoredEvent e)
    {
        switch (e.Type)
        {
            case "AccessRequested":
                x.Execute(@"INSERT INTO task_access(request_id, thread_id, agent_id, connection_id, resource, resource_name, resource_key, level, why, cause, state, behalf, requested_at)
                            VALUES (@id,@t,@a,@c,@r,@name,@key,@l,@why,@cause,'asking',@behalf,@at)",
                    new { id = e.Str("requestId"), t = e.Long("threadId"), a = e.Long("agentId"), c = e.LongOrNull("connectionId"), r = e.Str("resource"), name = e.Str("name"), key = e.Str("key"),
                          l = e.Str("level"), why = e.Str("why"), cause = e.Str("cause"), behalf = e.OnBehalfOf, at = e.OccurredAt });
                break;
            case "AccessGranted":
                x.Execute("UPDATE task_access SET state='granted', because=@because, scope=@scope, decided_by=@by, decided_at=@at WHERE request_id=@id",
                    new { id = e.Str("requestId"), because = e.Str("because"), scope = e.Str("scope") ?? "task", by = e.ActorId, at = e.OccurredAt });
                break;
            case "AccessRefused":
                x.Execute("UPDATE task_access SET state='refused', because=@because, decided_by=@by, decided_at=@at WHERE request_id=@id",
                    new { id = e.Str("requestId"), because = e.Str("because"), by = e.ActorId, at = e.OccurredAt });
                break;
            case "AccessEnded":
                foreach (var id in e.Data.GetProperty("requestIds").EnumerateArray())
                    x.Execute("UPDATE task_access SET state='ended', ended_at=@at, ended_because=@because WHERE request_id=@id", new { id = id.GetString(), at = e.OccurredAt, because = e.Str("because") });
                break;
            case "BranchPushed":
                x.Execute("INSERT OR REPLACE INTO task_pushes(position, thread_id, agent_id, connection_id, resource, branch, commit_id, asked_by, at) VALUES (@pos,@t,@a,@c,@r,@b,@commit,@by,@at)",
                    new { pos = e.Position, t = e.Long("threadId"), a = e.Long("agentId"), c = e.LongOrNull("connectionId"), r = e.Str("resource"), b = e.Str("branch"), commit = e.Str("commit"), by = e.LongOrNull("askedBy"), at = e.OccurredAt });
                break;
            // the ask Request access opened, and its answer: what Access decisions works through
            case "PermissionRequested" when e.Str("about") == "access":
                x.Execute("UPDATE task_access SET ask_post_id=@post WHERE request_id=@id", new { post = e.Long("postId"), id = e.Str("requestId") });
                break;
            case "PermissionGranted":
            case "PermissionDenied":
                x.Execute("UPDATE task_access SET answer=@answer, answered_by=@by WHERE ask_post_id=@post AND state='asking'",
                    new { answer = e.Type == "PermissionDenied" ? "deny" : e.Str("optionId"), by = e.ActorId, post = e.Long("postId") });
                break;
            // the task is over, or the connection is gone: Access ends works through what they covered
            case "ThreadResolved":
                x.Execute("UPDATE task_access SET task_over=1 WHERE thread_id=@t AND state IN ('asking','granted')", new { t = ThreadProjection.ThreadOf(e) });
                break;
            case "ConnectionRemoved":
                x.Execute("UPDATE task_access SET connection_gone=1 WHERE connection_id=@c AND state IN ('asking','granted')", new { c = e.Long("connectionId") });
                x.Execute("DELETE FROM standing_tools WHERE connection_id=@c", new { c = e.Long("connectionId") });
                break;
            // Standing access for tools: a project's tools, the teams a lead picked from the company's tool connections (Projects' events)
            case "ProjectToolAdded":
                x.Execute(@"INSERT OR REPLACE INTO standing_tools(project_id, connection_id, resource, name, resource_key, writes, added_by, added_at)
                            VALUES (@p,@c,@r,@name,@key,@writes,@by,@at)",
                    new { p = e.Long("projectId"), c = e.Long("connectionId"), r = e.Str("resource"), name = e.Str("name") ?? e.Str("resource"), key = e.Str("key"),
                          writes = e.Bool("writes") ? 1 : 0, by = e.ActorId, at = e.OccurredAt });
                break;
            case "ProjectToolWritesChanged":
                x.Execute("UPDATE standing_tools SET writes=@writes WHERE project_id=@p AND connection_id=@c AND resource=@r",
                    new { p = e.Long("projectId"), c = e.Long("connectionId"), r = e.Str("resource"), writes = e.Bool("writes") ? 1 : 0 });
                break;
            case "ProjectToolRemoved":
                x.Execute("DELETE FROM standing_tools WHERE project_id=@p AND connection_id=@c AND resource=@r", new { p = e.Long("projectId"), c = e.Long("connectionId"), r = e.Str("resource") });
                break;
            // Standing access: a project's repositories (a repository on a host a connection kind serves; a folder on a machine is none)
            case "WorkspaceAdded" when e.Str("kind") == "repository" && GitAddress.Parse(e.Str("url")) is { } address:
                x.Execute("INSERT OR REPLACE INTO standing_access(project_id, workspace_id, host, resource) VALUES (@p,@w,@h,@r)",
                    new { p = e.Long("projectId"), w = e.Long("workspaceId"), h = address.Host, r = address.Path });
                break;
            case "WorkspaceRemoved":
                x.Execute("DELETE FROM standing_access WHERE project_id=@p AND workspace_id=@w", new { p = e.Long("projectId"), w = e.Long("workspaceId") });
                break;
        }
    }
}
