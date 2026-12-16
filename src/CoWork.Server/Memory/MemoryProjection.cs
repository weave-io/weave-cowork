using System.Text.Json.Nodes;

namespace CoWork.Server;

/// <summary>
/// Memory layers, days of use and what harness sessions started with (Agents; memory, slice 1), inline. A memory's events are in its layer's
/// stream (memory-project-{id}, memory-agent-{id}); a save an agent made in a thread has a card there, a post of kind <c>memory</c> that follows
/// the memory (edited, forgotten, brought back). Days of use are the days a task started in a layer (TaskAccepted); expiry is computed from
/// them when read, never recorded.
/// </summary>
public sealed class MemoryProjection : IInlineProjection
{
    public void Apply(ProjectionContext x, StoredEvent e)
    {
        switch (e.Type)
        {
            case "MemorySaved":
            {
                var id = e.Str("memoryId")!;
                x.Execute(@"INSERT OR REPLACE INTO memories(id, layer, owner_id, kind, text, how, saved_by, told_by, thread_id, channel_id, post_id, lifetime, relearned, since, state, created_at)
                    VALUES (@id,@layer,@owner,@kind,@text,@how,@by,@told,@thread,@channel,@post,@lifetime,@relearned,@at,'kept',@at)",
                    new
                    {
                        id, layer = e.Str("layer"), owner = e.Long("ownerId"), kind = e.Str("kind"), text = e.Str("text"), how = e.Str("how"), by = e.ActorId,
                        told = e.LongOrNull("toldBy"), thread = e.LongOrNull("threadId"), channel = e.LongOrNull("channelId"), post = e.LongOrNull("postId"),
                        lifetime = e.LongOrNull("lifetime"), relearned = e.LongOrNull("relearned") ?? 0, at = e.OccurredAt,
                    });
                if (e.LongOrNull("postId") is { } card)
                {
                    var meta = new JsonObject
                    {
                        ["memory"] = new JsonObject
                        {
                            ["id"] = id, ["layer"] = e.Str("layer"), ["ownerId"] = e.Long("ownerId"), ["ownerName"] = e.Str("ownerName"), ["kind"] = e.Str("kind"),
                            ["how"] = e.Str("how"), ["toldBy"] = e.LongOrNull("toldBy"), ["replaces"] = e.Str("replaces"), ["learnedAgain"] = e.Bool("learnedAgain"),
                            ["lifetime"] = e.LongOrNull("lifetime"), ["state"] = "kept",
                        },
                    };
                    x.Execute("INSERT INTO posts(id, channel_id, thread_id, author_id, body, kind, meta, created_at, position) VALUES (@card,@ch,@t,@a,@body,'memory',@meta,@at,@pos)",
                        new { card, ch = e.Long("channelId"), t = e.Long("threadId"), a = e.ActorId, body = e.Str("text"), meta = meta.ToJsonString(), at = e.OccurredAt, pos = e.Position });
                }
                break;
            }
            case "MemoryReplaced":
                x.Execute("UPDATE memories SET state='replaced', replaced_by=@by WHERE id=@id", new { id = e.Str("memoryId"), by = e.Str("replacedBy") });
                Card(x, e, "replaced");
                break;
            case "MemoryEdited":
                x.Execute("UPDATE memories SET text=@text, changed_by=@by, changed_at=@at WHERE id=@id", new { id = e.Str("memoryId"), text = e.Str("text"), by = e.ActorId, at = e.OccurredAt });
                x.Execute("UPDATE posts SET body=@text, position=@pos WHERE id=(SELECT post_id FROM memories WHERE id=@id)",
                    new { id = e.Str("memoryId"), text = e.Str("text"), at = e.OccurredAt, pos = e.Position });
                break;
            case "MemoryForgotten":
                // forgotten: it leaves the layer and no harness session starts with it again; Undo on its card brings it back
                x.Execute("UPDATE memories SET state='forgotten', changed_by=@by, changed_at=@at WHERE id=@id", new { id = e.Str("memoryId"), by = e.ActorId, at = e.OccurredAt });
                Card(x, e, "forgotten");
                break;
            case "MemoryRestored":
                x.Execute("UPDATE memories SET state='kept', replaced_by=NULL, changed_by=@by, changed_at=@at WHERE id=@id", new { id = e.Str("memoryId"), by = e.ActorId, at = e.OccurredAt });
                Card(x, e, "kept");
                break;
            case "MemoryLoaded":
            {
                var ids = e.Data.GetProperty("memoryIds").EnumerateArray().Select(i => i.GetString()!).ToArray();
                x.Execute("INSERT OR REPLACE INTO memory_loads(thread_id, agent_id, ids, tokens, left_out, loaded_at) VALUES (@t,@a,@ids,@tokens,@left,@at)",
                    new { t = e.Long("threadId"), a = e.Long("agentId"), ids = System.Text.Json.JsonSerializer.Serialize(ids), tokens = e.LongOrNull("tokens") ?? 0, left = e.LongOrNull("leftOut") ?? 0, at = e.OccurredAt });
                foreach (var id in ids) x.Execute("UPDATE memories SET uses=uses+1 WHERE id=@id", new { id });
                break;
            }
            // days of use: a task started in a project, and for an agent
            case "TaskAccepted":
            {
                var day = MemoryRules.Day(e.OccurredAt);
                if (e.LongOrNull("projectId") is { } project)
                    x.Execute("INSERT OR IGNORE INTO memory_days(layer, owner_id, day) VALUES ('project',@project,@day)", new { project, day });
                x.Execute("INSERT OR IGNORE INTO memory_days(layer, owner_id, day) VALUES ('agent',@agent,@day)", new { agent = e.Long("agentId"), day });
                break;
            }
        }
    }

    /// <summary>The memory's card in its thread, if it has one, says where the memory stands; its position moves on so browsers get it again.</summary>
    static void Card(ProjectionContext x, StoredEvent e, string state) =>
        x.Execute("UPDATE posts SET meta=json_set(meta, '$.memory.state', @state), position=@pos WHERE id=(SELECT post_id FROM memories WHERE id=@id)",
            new { id = e.Str("memoryId"), state, pos = e.Position });
}
