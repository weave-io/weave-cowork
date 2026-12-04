namespace CoWork.Runner;

/// <summary>
/// Files that only the runner's own user may open: the ones that hold tokens (agents.json, pools.json). A file is replaced through a temporary one
/// that is owner-only from the moment it exists, in a folder created owner-only, so no other user can open it even while it's written; a file an
/// older runner left open to others is closed when it's read. Windows has no file modes: there a file takes its folder's access list.
/// </summary>
public static class OwnerOnly
{
    const UnixFileMode ReadWrite = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    const UnixFileMode Owners = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    /// <summary>Replaces <paramref name="path"/> with <paramref name="text"/>, creating its folder if it's missing.</summary>
    public static void Replace(string path, string text)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(dir); else Directory.CreateDirectory(dir, Owners);
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = ReadWrite;
        try
        {
            using (var f = new StreamWriter(new FileStream(tmp, options))) f.Write(text);
            File.Move(tmp, path, overwrite: true);
        }
        catch { try { File.Delete(tmp); } catch { } throw; }
    }

    /// <summary>Takes away what the group and others may do with an existing file. False if that couldn't be done (another user owns it).</summary>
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
