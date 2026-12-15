using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace CoWork.Server.Tests;

/// <summary>What a server holds and answers, as text, to compare a server before and after a rebuild, an upgrade or a restart.</summary>
public static class ServerSnapshot
{
    /// <summary>Every table the projections keep, as text, rows in key order.</summary>
    public static string Tables(string dbPath)
    {
        using var c = new SqliteConnection($"Data Source={dbPath}"); c.Open();
        var sb = new StringBuilder();
        foreach (var t in Projections.Tables.OrderBy(t => t, StringComparer.Ordinal))
        {
            using var count = c.CreateCommand(); count.CommandText = $"SELECT COUNT(*) FROM pragma_table_info('{t}')";
            var columns = Convert.ToInt32(count.ExecuteScalar());
            using var cmd = c.CreateCommand(); cmd.CommandText = $"SELECT * FROM {t} ORDER BY {(columns > 1 ? "1, 2" : "1")}";
            using var r = cmd.ExecuteReader();
            while (r.Read()) sb.Append(t).Append(": ").AppendLine(string.Join(" | ", Enumerable.Range(0, r.FieldCount).Select(i => r.IsDBNull(i) ? "∅" : r.GetValue(i).ToString())));
        }
        return sb.ToString();
    }

    /// <summary>What the app answers: bootstrap, every visible channel's feed and every thread, for each person.</summary>
    public static async Task<string> Answers(TestApp app, params Person[] people)
    {
        var sb = new StringBuilder();
        foreach (var p in people)
        {
            var boot = await p.Http.GetFromJsonAsync<JsonElement>("/api/bootstrap");
            sb.AppendLine(p.Handle + " bootstrap " + boot.GetRawText());
            foreach (var ch in boot.GetProperty("channels").EnumerateArray().Where(c => c.GetProperty("kind").GetString() == "text"))
            {
                var feed = await p.Http.GetFromJsonAsync<JsonElement>($"/api/channels/{ch.GetProperty("id").GetInt64()}/posts");
                sb.AppendLine(p.Handle + " feed " + feed.GetRawText());
                foreach (var post in feed.EnumerateArray().Where(x => x.GetProperty("hasThread").GetBoolean()))
                    sb.AppendLine(p.Handle + " thread " + (await p.Http.GetFromJsonAsync<JsonElement>($"/api/threads/{post.GetProperty("id").GetInt64()}")).GetRawText());
            }
        }
        return sb.ToString();
    }
}
