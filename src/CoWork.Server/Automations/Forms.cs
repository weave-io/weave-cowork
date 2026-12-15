using System.Text;
using Dapper;

namespace CoWork.Server;

/// <summary>
/// Forms (Automations): a lead puts a form in a channel (an automation whose trigger is the form), and while it's on it is in that channel's
/// composer, under +. Fill in form posts the answers as the person (Conversation's MessagePosted, with the form's answers) and records
/// FormFilledIn; that post is the automation's work. The answers are the person's words, so they read as the person's.
/// </summary>
public sealed class Forms(Db db, IEventStore store)
{
    public sealed record Outcome(int Status, string? Refused, long? PostId = null);

    public Outcome Fill(long automationId, string?[]? answers, long by)
    {
        AutomationRow? a;
        using (var c = db.Open())
        {
            a = Automations.Find(c, automationId);
            if (a is null || !a.Parsed.Trigger.IsForm || !Access.CanSee(c, a.Parsed.Trigger.ChannelId, by)) return new(404, "No such form.");
            if (!a.On) return new(409, "That form isn't taking answers: its automation is off.");
        }
        var form = a.Parsed.Trigger.Form!;
        var given = (answers ?? []).Select(x => (x ?? "").Trim()).ToArray();
        if (given.Length != form.Questions.Length) return new(400, "Answer the form's questions.");
        for (var i = 0; i < given.Length; i++)
        {
            if (form.Questions[i].Required && given[i].Length == 0) return new(400, $"Answer “{form.Questions[i].Label}”.");
            if (given[i].Length > 4000) return new(400, $"The answer to “{form.Questions[i].Label}” is too long (4,000 characters at most).");
        }
        var body = new StringBuilder($"**{form.Title}**");
        for (var i = 0; i < given.Length; i++) if (given[i].Length > 0) body.Append($"\n\n**{form.Questions[i].Label}**\n{given[i]}");
        long postId = 0;
        var channelId = a.Parsed.Trigger.ChannelId;
        store.Append(d =>
        {
            postId = d.NextId("posts");
            var batch = new Batch();
            var posted = batch.Add(new NewEvent($"channel-{channelId}", "MessagePosted", new
            {
                postId, channelId, threadId = (long?)null, body = body.ToString(), mentions = Array.Empty<string>(),
                form = new { automationId, title = form.Title, answers = form.Questions.Select((q, i) => new { label = q.Label, value = given[i] }).ToArray() },
            }, by));
            batch.Add(new NewEvent(Automations.Stream(automationId), "FormFilledIn", new { automationId, postId, channelId }, by, by, CausedByIndex: posted));
            return batch.Events;
        });
        return new(200, null, postId);
    }
}
