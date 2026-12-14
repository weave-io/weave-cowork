using System.Security.Cryptography;
using System.Text;

namespace CoWork.Server;

/// <summary>
/// The updater's own token (Hosting): what lets an updater report to <c>/api/hosting/updates</c>. At start the server writes a new one to its data
/// folder (<c>updater.token</c>, readable only by the server's user) if there is none, and keeps only its hash; the updater on the same machine
/// reads the file. Replacing the file and restarting the server changes it. Nothing else opens this door.
/// </summary>
public sealed class UpdaterToken
{
    readonly byte[] _hash;

    public string Path { get; }

    public UpdaterToken(string path, ILogger<UpdaterToken>? log = null)
    {
        Path = path;
        if (!File.Exists(path))
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!);
            var tmp = path + "." + Guid.NewGuid().ToString("N");
            OwnerOnly.WriteNew(tmp, Encoding.UTF8.GetBytes(Tokens.NewToken() + "\n"));
            try { File.Move(tmp, path); } catch (IOException) { File.Delete(tmp); }      // another start wrote it first
        }
        else if (!OwnerOnly.Close(path))                                                    // made by hand, readable by others
            log?.LogWarning("The updater's token {Path} can be read by other users on this machine, and the server's user can't change that: " +
                "make the server's user its owner, or `chmod 600` it.", path);
        _hash = HashOf(File.ReadAllText(path).Trim());
    }

    /// <summary>Whether this is the updater's token.</summary>
    public bool Is(string? token) => !string.IsNullOrWhiteSpace(token) && CryptographicOperations.FixedTimeEquals(HashOf(token.Trim()), _hash);

    static byte[] HashOf(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));
}
