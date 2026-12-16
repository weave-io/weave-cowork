using System.Reflection;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>
/// The built-in librarian (Agents; docs/build/library.md, slice 2): an ordinary team agent that CoWork knows how to make. An admin sets it up from
/// Settings › Agents with the usual team-agent form, prefilled with what is here (its handle, its name, CoWork's instructions); they pick its
/// harness and model. Its creation says it is the built-in librarian (<c>AgentCreated.builtIn: "librarian"</c>), and there is one at a time. It
/// is edited and removed like any team agent, and does nothing until a lead turns a project's library on, which gives it the librarian role.
/// </summary>
public static class BuiltInLibrarian
{
    public const string Name = Libraries.BuiltInLibrarian;
    public const string Handle = "librarian";
    public const string DisplayName = "Librarian";
    public const string About = "Keeps the project's library and answers from it";

    /// <summary>CoWork's instructions for it, kept in the server (Agents/librarian-instructions.md); the admin may edit them.</summary>
    public static readonly string Instructions = Embedded();

    /// <summary>The built-in librarian that is set up (not removed), if any.</summary>
    public static MemberRow? Find(SqliteConnection c) =>
        c.QueryFirstOrDefault<long?>("SELECT a.member_id FROM agents a JOIN members m ON m.id=a.member_id WHERE a.built_in=@Name AND m.removed=0 ORDER BY a.member_id LIMIT 1", new { Name }) is { } id
            ? Q.Member(c, id) : null;

    static string Embedded()
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("CoWork.Server.librarian-instructions.md")
            ?? throw new InvalidOperationException("librarian-instructions.md isn't embedded.");
        return new StreamReader(s).ReadToEnd().Trim();
    }
}
