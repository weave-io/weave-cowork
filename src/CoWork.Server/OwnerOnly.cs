namespace CoWork.Server;

/// <summary>
/// Files and folders that only the server's own user may open: the secrets it keeps on disk (the artifact signing key, the key ring). A new file is
/// owner-only from the moment it exists, never written first and closed after; an existing one that others can open (left by an older build, or
/// made by hand) is closed on start. Windows has no file modes: there a file takes its folder's access list.
/// </summary>
public static class OwnerOnly
{
    const UnixFileMode ReadWrite = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    const UnixFileMode Owners = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    /// <summary>Writes a file that doesn't exist yet, created readable and writable by its owner only. Throws if it exists.</summary>
    public static void WriteNew(string path, ReadOnlySpan<byte> bytes)
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = ReadWrite;
        using var f = new FileStream(path, options);
        f.Write(bytes);
    }

    /// <summary>Takes away what the group and others may do with an existing file or folder. False if that couldn't be done (another user owns it).</summary>
    public static bool Close(string path)
    {
        if (OperatingSystem.IsWindows()) return true;
        try
        {
            var mode = File.GetUnixFileMode(path);
            if ((mode & ~Owners) != 0) File.SetUnixFileMode(path, mode & Owners);
            return true;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException) { return false; }
    }
}
