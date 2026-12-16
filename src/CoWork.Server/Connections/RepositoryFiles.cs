namespace CoWork.Server;

/// <summary>A file on a branch: its text and its revision (the host's id for this content, which changes only when the file does).</summary>
public sealed record RepositoryFile(string Text, string Revision);

/// <summary>A branch as its host has it: the commit at its head, and whether the host protects it (only reviewed changes go in).</summary>
public sealed record BranchHead(string Commit, bool Protected);

/// <summary>A commit a git host made for CoWork: the commit, and the file's new revision.</summary>
public sealed record FileCommitted(string Commit, string Revision);

/// <summary>A pull request a git host opened: its number and its web address.</summary>
public sealed record PullRequestOpened(int Number, string Url);

/// <summary>The branch moved under a change: the file's revision there isn't the one the change was made from.</summary>
public sealed class BranchMovedException(string message) : Exception(message);

/// <summary>
/// What a git host kind does for documents (writing together, slice 2): read a file on a branch, say a branch's head and whether it's protected,
/// commit one file to a branch on top of the revision it was read at, make a branch, and open a pull request; always as the company (CoWork),
/// with a credential for that one repository. A kind that can't leaves this out, and its repositories' files don't open as documents. Everything
/// vendor-specific stays in the kind (GitHubConnections).
/// </summary>
public interface IRepositoryFiles
{
    Task<RepositoryFile?> ReadFileAsync(KindSetup setup, ConnectionRow connection, string repository, string branch, string path, CancellationToken ct);
    Task<BranchHead?> BranchAsync(KindSetup setup, ConnectionRow connection, string repository, string branch, CancellationToken ct);
    /// <summary>Commits <paramref name="text"/> as <paramref name="path"/> on <paramref name="branch"/>, on top of <paramref name="revision"/> (null: a
    /// new file); a <see cref="BranchMovedException"/> when the file there is at another revision now.</summary>
    Task<FileCommitted> CommitFileAsync(KindSetup setup, ConnectionRow connection, string repository, string branch, string path, string text, string? revision, string message, CancellationToken ct);
    /// <summary>Makes <paramref name="branch"/> at <paramref name="fromCommit"/>; nothing when it's there already.</summary>
    Task CreateBranchAsync(KindSetup setup, ConnectionRow connection, string repository, string branch, string fromCommit, CancellationToken ct);
    /// <summary>A pull request from <paramref name="head"/> into <paramref name="into"/>; the one already open between them, if there is one.</summary>
    Task<PullRequestOpened> OpenPullRequestAsync(KindSetup setup, ConnectionRow connection, string repository, string head, string into, string title, string body, CancellationToken ct);
}
