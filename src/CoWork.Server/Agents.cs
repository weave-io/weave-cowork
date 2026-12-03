using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CoWork.Contracts;
using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.AspNetCore.SignalR;

namespace CoWork.Server;

public static class RunnerTokens
{
    /// <summary>The personal agent a runner token speaks for: its agent not removed, and not a team agent, whose threads run in sandboxes with
    /// thread tokens (a runner token for one, from before the server refused to enrol a runner for it, opens nothing).</summary>
    public static long? Find(SqliteConnection c, string hash) =>
        c.QueryFirstOrDefault<long?>(@"SELECT rs.agent_id FROM runner_secrets rs JOIN members m ON m.id=rs.agent_id JOIN agents a ON a.member_id=rs.agent_id
            WHERE rs.token_hash=@hash AND m.removed=0 AND a.placement<>'pool'", new { hash });
}

public static class Tokens
{
    public static string Hash(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s))).ToLowerInvariant();
    public static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
    private const string Alphabet = "ABCDEFGHJKMNPQRSTVWXYZ23456789";
    public static string NewCode()
    {
        var chars = new char[9];
        for (var i = 0; i < 9; i++) chars[i] = i == 4 ? '-' : Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        return new string(chars);
    }
    public static string NewInviteCode() => Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
}

/// <summary>Which agents have a runner connected, and on which connection.</summary>
public sealed class RunnerRegistry
{
    private readonly ConcurrentDictionary<long, string> _conn = new();
    public bool IsOnline(long agentId) => _conn.ContainsKey(agentId);
    public string? ConnectionOf(long agentId) => _conn.TryGetValue(agentId, out var c) ? c : null;
    public void Set(long agentId, string conn) => _conn[agentId] = conn;
    public bool Remove(long agentId, string conn) => _conn.TryRemove(new KeyValuePair<long, string>(agentId, conn));
    public void ForceRemove(long agentId) => _conn.TryRemove(agentId, out _);
}
