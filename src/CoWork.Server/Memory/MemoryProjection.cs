using System.Text.Json.Nodes;

namespace CoWork.Server;

/// <summary>
/// Memory layers, days of use and what harness sessions started with (Agents; memory, slices 1 to 4), inline. A memory's events are in its
/// layer's stream (memory-server, memory-project-{id}, memory-channel-{id}, memory-agent-{id}, memory-person-{id}); a save an agent made in a project's or a
/// channel's thread has a card there, a post of kind <c>memory</c> that follows the memory (edited, forgotten, brought back, moved). A person's
/// memory has no card; neither a person's nor a channel's has its text in its events: it is read from memory_texts (kept by Memory's commands,
/// outside the events), and blanked here when it's forgotten, so a rebuild gives the same. Days of use are the days a task started in a layer (TaskAccepted); expiry is computed from them when read, never recorded.
/// </summary>
public sealed class MemoryProjection : IInlineProjection
{
    public void Apply(ProjectionContext x, StoredEvent e)
    {
        switch (e.Type)
        {
            case "MemorySaved":
            case "MemorySuggested":
            {
                var id = e.Str("memoryId")!;
                // a person's memory: its text and how are kept apart (memory_texts), never in the event; gone once it's forgotten
                // a suggestion the automation made (a lesson learned in two projects) has no member behind it: CoWork's, 0
                var takes = e.Data.TryGetProperty("takesThePlaceOf", out var tp) && tp.ValueKind == System.Text.Json.JsonValueKind.Array ? tp.GetRawText() : null;
                x.Execute(@"INSERT OR REPLACE INTO memories(id, layer, owner_id, kind, text, how, saved_by, told_by, thread_id, channel_id, post_id, lifetime, relearned, since, state, takes_place_of, created_at)
                    VALUES (@id,@layer,@owner,@kind,COALESCE(@text,(SELECT text FROM memory_texts WHERE memory_id=@id),''),COALESCE(@how,(SELECT how FROM memory_texts WHERE memory_id=@id)),
                        @by,@told,@thread,@channel,@post,@lifetime,@relearned,@at,@state,@takes,@at)",
                    new
                    {
                        id, layer = e.Str("layer"), owner = e.Long("ownerId"), kind = e.Str("kind"), text = e.Str("text"), how = e.Str("how"), by = e.ActorId ?? 0, takes,
                        told = e.LongOrNull("toldBy"), thread = e.LongOrNull("threadId"), channel = e.LongOrNull("channelId"), post = e.LongOrNull("postId"),
                        lifetime = e.LongOrNull("lifetime"), relearned = e.LongOrNull("relearned") ?? 0, at = e.OccurredAt, state = e.Type == "MemorySuggested" ? "suggested" : "kept",
                    });
                if (e.Data.TryGetProperty("sources", out var sources) && sources.ValueKind == System.Text.Json.JsonValueKind.Array)
                    foreach (var ch in sources.EnumerateArray()) x.Execute("INSERT OR IGNORE INTO memory_sources(memory_id, channel_id) VALUES (@id,@ch)", new { id, ch = ch.GetInt64() });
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
                    // a channel's memory: the card's text is read from memory_texts too (the channel's people are the thread's)
                    x.Execute(@"INSERT INTO posts(id, channel_id, thread_id, author_id, body, kind, meta, created_at, position)
                        VALUES (@card,@ch,@t,@a,COALESCE(@body,(SELECT text FROM memory_texts WHERE memory_id=@id),''),'memory',@meta,@at,@pos)",
                        new { card, id, ch = e.Long("channelId"), t = e.Long("threadId"), a = e.ActorId, body = e.Str("text"), meta = meta.ToJsonString(), at = e.OccurredAt, pos = e.Position });
                }
                break;
            }
            case "MemoryReplaced":
                x.Execute("UPDATE memories SET state='replaced', replaced_by=@by WHERE id=@id", new { id = e.Str("memoryId"), by = e.Str("replacedBy") });
                Card(x, e, "replaced");
                break;
            case "MemoryEdited":
                x.Execute("UPDATE memories SET text=COALESCE(@text,(SELECT text FROM memory_texts WHERE memory_id=@id),text), changed_by=@by, changed_at=@at WHERE id=@id",
                    new { id = e.Str("memoryId"), text = e.Str("text"), by = e.ActorId, at = e.OccurredAt });
                x.Execute("UPDATE posts SET body=(SELECT text FROM memories WHERE id=@id), position=@pos WHERE id=(SELECT post_id FROM memories WHERE id=@id)",
                    new { id = e.Str("memoryId"), pos = e.Position });
                break;
            case "MemoryForgotten":
                // forgotten: it leaves the layer and no harness session starts with it again; Undo on its card brings it back
                // a person's or a channel's (or a suggestion for Lumen Labs holding a person's text): its text was deleted, so nothing of it stays
                // here either, its card included
                x.Execute(@"UPDATE memories SET state='forgotten', changed_by=@by, changed_at=@at,
                    text=CASE WHEN layer IN ('person','channel') OR @deleted THEN '' ELSE text END, how=CASE WHEN layer IN ('person','channel') OR @deleted THEN NULL ELSE how END WHERE id=@id",
                    new { id = e.Str("memoryId"), by = e.ActorId, at = e.OccurredAt, deleted = e.Bool("textDeleted") });
                x.Execute("UPDATE posts SET body='', meta=json_remove(meta, '$.memory.how') WHERE id=(SELECT post_id FROM memories WHERE id=@id AND layer='channel')", new { id = e.Str("memoryId") });
                Card(x, e, "forgotten");
                break;
            case "MemoryMoved":
            {
                // to another layer: a text kept apart that moved where texts are in the events comes with the event
                var id = e.Str("memoryId");
                x.Execute("UPDATE memories SET layer=@layer, owner_id=@owner, text=COALESCE(@text,text), how=COALESCE(@how,how), changed_by=@by, changed_at=@at WHERE id=@id",
                    new { id, layer = e.Str("toLayer"), owner = e.Long("toOwnerId"), text = e.Str("text"), how = e.Str("how"), by = e.ActorId, at = e.OccurredAt });
                x.Execute(@"UPDATE posts SET meta=json_set(meta, '$.memory.layer', @layer, '$.memory.ownerId', @owner, '$.memory.ownerName', @name, '$.memory.how', (SELECT how FROM memories WHERE id=@id)),
                    body=(SELECT text FROM memories WHERE id=@id), position=@pos WHERE id=(SELECT post_id FROM memories WHERE id=@id)",
                    new { id, layer = e.Str("toLayer"), owner = e.Long("toOwnerId"), name = e.Str("toOwnerName"), pos = e.Position });
                break;
            }
            case "MemoryKept":
                // a suggestion kept (by its person, an admin, a lead): its days of use count from now; a text kept apart while it waited comes with it
                x.Execute("UPDATE memories SET state='kept', since=@at, changed_by=@by, changed_at=@at, text=COALESCE(@text,text), how=COALESCE(@how,how) WHERE id=@id AND state='suggested'",
                    new { id = e.Str("memoryId"), by = e.ActorId, at = e.OccurredAt, text = e.Str("text"), how = e.Str("how") });
                break;
            case "MemoryMarkedShared":
            case "MemoryUnmarkedShared":
                x.Execute("UPDATE memories SET shared=@shared WHERE id=@id", new { id = e.Str("memoryId"), shared = e.Type == "MemoryMarkedShared" });
                break;
            case "MemorySettingsChanged":
                x.Execute("INSERT INTO memory_settings(person_id, learn) VALUES (@p,@learn) ON CONFLICT(person_id) DO UPDATE SET learn=@learn", new { p = e.Long("personId"), learn = e.Str("learn") });
                break;
            // the knobs (MemoryPolicy): each a view of its latest event
            case "MemoryServerSettingsChanged":
                x.Execute(@"INSERT INTO memory_server_settings(id, mode, layers_off, budget, lifetime) VALUES (0,@mode,@off,@budget,@lifetime)
                    ON CONFLICT(id) DO UPDATE SET mode=@mode, layers_off=@off, budget=@budget, lifetime=@lifetime",
                    new { mode = e.Str("mode"), off = e.Data.GetProperty("layersOff").GetRawText(), budget = e.Long("budget"), lifetime = e.Str("lifetime") });
                break;
            case "MemoryProjectSettingsChanged":
                x.Execute("INSERT INTO memory_project_settings(project_id, saves, edit) VALUES (@p,@saves,@edit) ON CONFLICT(project_id) DO UPDATE SET saves=@saves, edit=@edit",
                    new { p = e.Long("projectId"), saves = e.Str("saves"), edit = e.Str("edit") });
                break;
            case "MemoryAgentSettingsChanged":
                x.Execute("INSERT INTO memory_agent_settings(agent_id, starts_off, may_save) VALUES (@a,@off,@may) ON CONFLICT(agent_id) DO UPDATE SET starts_off=@off, may_save=@may",
                    new { a = e.Long("agentId"), off = e.Data.GetProperty("startsOff").GetRawText(), may = e.Bool("maySave") ? 1 : 0 });
                break;
            case "MemoryRestored":
                x.Execute("UPDATE memories SET state='kept', replaced_by=NULL, changed_by=@by, changed_at=@at WHERE id=@id", new { id = e.Str("memoryId"), by = e.ActorId, at = e.OccurredAt });
                Card(x, e, "kept");
                break;
            case "MemoryLoaded":
            {
                var ids = e.Data.GetProperty("memoryIds").EnumerateArray().Select(i => i.GetString()!).ToArray();
                // a person's own memories, in their stream: kept apart from the thread's, so only they can read or count them
                if (e.LongOrNull("personId") is { } person)
                    x.Execute("INSERT OR REPLACE INTO memory_person_loads(thread_id, agent_id, person_id, ids, tokens, left_out, loaded_at) VALUES (@t,@a,@person,@ids,@tokens,@left,@at)",
                        new { t = e.Long("threadId"), a = e.Long("agentId"), person, ids = System.Text.Json.JsonSerializer.Serialize(ids), tokens = e.LongOrNull("tokens") ?? 0, left = e.LongOrNull("leftOut") ?? 0, at = e.OccurredAt });
                else
                    x.Execute("INSERT OR REPLACE INTO memory_loads(thread_id, agent_id, ids, tokens, left_out, loaded_at) VALUES (@t,@a,@ids,@tokens,@left,@at)",
                        new { t = e.Long("threadId"), a = e.Long("agentId"), ids = System.Text.Json.JsonSerializer.Serialize(ids), tokens = e.LongOrNull("tokens") ?? 0, left = e.LongOrNull("leftOut") ?? 0, at = e.OccurredAt });
                foreach (var id in ids) x.Execute("UPDATE memories SET uses=uses+1 WHERE id=@id", new { id });
                break;
            }
            // days of use: a task started anywhere (Lumen Labs'), in a project, in a channel, for an agent, and for a person
            case "TaskAccepted":
            {
                var day = MemoryRules.Day(e.OccurredAt);
                x.Execute("INSERT OR IGNORE INTO memory_days(layer, owner_id, day) VALUES ('server',0,@day)", new { day });
                if (e.LongOrNull("projectId") is { } project)
                    x.Execute("INSERT OR IGNORE INTO memory_days(layer, owner_id, day) VALUES ('project',@project,@day)", new { project, day });
                if (e.LongOrNull("channelId") is { } channel)
                    x.Execute("INSERT OR IGNORE INTO memory_days(layer, owner_id, day) VALUES ('channel',@channel,@day)", new { channel, day });
                x.Execute("INSERT OR IGNORE INTO memory_days(layer, owner_id, day) VALUES ('agent',@agent,@day)", new { agent = e.Long("agentId"), day });
                // and for whoever gave the work: a person's learned memories last their days of use
                if (e.OnBehalfOf is { } person)
                    x.Execute("INSERT OR IGNORE INTO memory_days(layer, owner_id, day) VALUES ('person',@person,@day)", new { person, day });
                break;
            }
        }
    }

    /// <summary>The memory's card in its thread, if it has one, says where the memory stands; its position moves on so browsers get it again.</summary>
    static void Card(ProjectionContext x, StoredEvent e, string state) =>
        x.Execute("UPDATE posts SET meta=json_set(meta, '$.memory.state', @state), position=@pos WHERE id=(SELECT post_id FROM memories WHERE id=@id)",
            new { id = e.Str("memoryId"), state, pos = e.Position });
}
