using System.Security.Cryptography;
using Dapper;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>What reading a server secret found: its value, nothing, or a value this server's key ring can't decrypt (the key ring was lost or replaced).</summary>
public sealed record SecretRead(string? Value, bool Unreadable)
{
    public static readonly SecretRead None = new(null, false);
    public static readonly SecretRead CantBeRead = new(null, true);
}

/// <summary>
/// The server's own secrets that it has to read back, unlike tokens and codes (kept as hashes): each model provider's key, and connections'. Each is encrypted with
/// ASP.NET Core Data Protection, whose key ring is files under the data folder (<see cref="KeyRing"/>) and never in the database, so the database
/// or a copy of it alone gives nothing away. Each secret is bound to its name, so one can't be copied over another.
/// </summary>
public sealed class ServerSecrets(IDataProtectionProvider dataProtection, ILogger<ServerSecrets> log)
{
    public const string ModelApiKey = "model_api_key";

    /// <summary>A model provider's key. Provider 1, the one set before there were several, keeps the name its key was saved under.</summary>
    public static string ProviderKey(long providerId) => providerId == ModelProviderProjection.FirstProvider ? ModelApiKey : $"model_provider_{providerId}";

    static readonly Dictionary<string, string> WhereToEnterIt = new() { [ModelApiKey] = "the model provider's key, in Server settings → Models" };

    IDataProtector For(string key) => dataProtection.CreateProtector("CoWork.ServerSecrets", key);

    /// <summary>The secret, encrypted for <see cref="Write"/>. Encrypt before a decision: a decision may run again, and each encryption differs.</summary>
    public string Protect(string key, string value) => For(key).Protect(value);

    public static void Write(IDecisionContext d, string key, string protectedValue) =>
        d.Execute("INSERT OR REPLACE INTO server_secrets(key, value, protected) VALUES (@key, @protectedValue, 1)", new { key, protectedValue });

    public static void Remove(IDecisionContext d, string key) => d.Execute("DELETE FROM server_secrets WHERE key=@key", new { key });

    public SecretRead Read(SqliteConnection c, string key)
    {
        var row = c.QueryFirstOrDefault<(string? Value, long Protected)>("SELECT value, protected FROM server_secrets WHERE key=@key", new { key });
        if (row.Value is null) return SecretRead.None;
        if (row.Protected == 0) return new(row.Value, false);
        try { return new(For(key).Unprotect(row.Value), false); }
        catch (CryptographicException) { return SecretRead.CantBeRead; }
    }

    /// <summary>
    /// At start, before anything reads a secret: encrypts what an older build kept in plain text, leaving no copy of the plain text in the
    /// database's files, then says in the log which secrets this key ring can't read and how to put that right. Never stops the server.
    /// </summary>
    public void OnStart(Db db, string keyRing)
    {
        foreach (var open in KeyRing.CloseToOthers(keyRing))
            log.LogWarning("{Path} in the key ring can be opened by other users on this machine, and the server's user can't change that: make the " +
                "server's user its owner, or `chmod 700` the key ring's folder and `chmod 600` its files.", open);
        using var c = db.Open();
        var plain = c.Query<(string Key, string Value)>("SELECT key, value FROM server_secrets WHERE protected=0").ToList();
        if (plain.Count > 0)
        {
            c.Execute("PRAGMA secure_delete=ON");                     // the plain text's old space in the file is zeroed, not just marked free
            using (var tx = c.BeginTransaction())
            {
                foreach (var (key, value) in plain)
                    c.Execute("UPDATE server_secrets SET value=@v, protected=1 WHERE key=@key", new { key, v = Protect(key, value) }, tx);
                tx.Commit();
            }
            c.Execute("PRAGMA wal_checkpoint(TRUNCATE)");             // and the write-ahead log is emptied into the file
            c.Execute("PRAGMA secure_delete=OFF");
            log.LogWarning("Encrypted {Count} server secret(s) that an older build kept in plain text, with the key ring in {KeyRing}. Database copies " +
                "made before this upgrade still hold them in plain text: delete those copies, or replace the secrets at their source.", plain.Count, keyRing);
        }
        foreach (var key in c.Query<string>("SELECT key FROM server_secrets"))
            if (Read(c, key).Unreadable)
                log.LogError("A server secret can't be read with the key ring in {KeyRing}: the key ring it was saved with was lost or replaced. " +
                    "Put that key ring back from a backup, or enter the secret again: {Secret}.", keyRing,
                    WhereToEnterIt.GetValueOrDefault(key, key.StartsWith("model_provider_") ? $"model provider {key[15..]}'s key, in Server settings → Models" : key.StartsWith("connection_kind_") ? $"the secret of {key[16..]}'s app, in Connections" : key.StartsWith("connection_") ? $"connection {key[11..]}'s token: connect it again in Connections" : key));
    }
}

/// <summary>Where the server keeps its Data Protection key ring: the keys that encrypt <see cref="ServerSecrets"/> and sign the sign-in cookie.
/// A folder under the data folder, readable by the server's user only. Back it up with the database, but keep the two copies apart.</summary>
public static class KeyRing
{
    public static string Path(IConfiguration cfg, string dataFolder) => cfg["COWORK_KEYS"] ?? System.IO.Path.Combine(dataFolder, "keys");

    public static DirectoryInfo Folder(string path) => OperatingSystem.IsWindows()
        ? Directory.CreateDirectory(path)
        : Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

    /// <summary>Closes a key ring folder, and the key files in it, that others can open (made by hand, a volume, an older build). Returns what
    /// it couldn't close.</summary>
    public static IReadOnlyList<string> CloseToOthers(string path) =>
        !Directory.Exists(path) ? [] : Directory.EnumerateFiles(path).Prepend(path).Where(p => !OwnerOnly.Close(p)).ToList();
}
