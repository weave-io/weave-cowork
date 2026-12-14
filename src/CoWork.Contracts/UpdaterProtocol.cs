namespace CoWork.Contracts;

/// <summary>
/// What an updater tells the server (Hosting, ideas/version-and-updates): an updater replaces the server's build with a newer one, outside the
/// server, and reports what it did. It posts one <see cref="UpdateReport"/> at a time to <see cref="Route"/>, with the updater's token (the
/// server writes it to its data folder, <c>updater.token</c>) as a bearer token. The updater says what it knows; the server names no git host.
/// </summary>
public static class UpdaterProtocol
{
    public const string Route = "/api/hosting/updates";
    /// <summary>The file in the server's data folder that holds the updater's token, readable only by the server's user.</summary>
    public const string TokenFile = "updater.token";

    /// <summary>How the updater is set up: <see cref="UpdateReport.Updater"/>, <see cref="UpdateReport.Machine"/>, <see cref="UpdateReport.Follows"/>,
    /// <see cref="UpdateReport.EveryMinutes"/>, <see cref="UpdateReport.Automatic"/> and the commands people run on its machine.</summary>
    public const string SetUp = "setup";
    /// <summary>What main has: <see cref="UpdateReport.Behind"/>, <see cref="UpdateReport.Passed"/> and <see cref="UpdateReport.Newest"/>.</summary>
    public const string Main = "main";
    /// <summary>An update started: <see cref="UpdateReport.From"/>, <see cref="UpdateReport.To"/>, <see cref="UpdateReport.Step"/>.</summary>
    public const string Started = "started";
    /// <summary>An update reached a step: <see cref="UpdateReport.From"/>, <see cref="UpdateReport.To"/>, <see cref="UpdateReport.Step"/>, and when
    /// the updater knows them, its <see cref="UpdateReport.Number"/> out of <see cref="UpdateReport.Of"/>. Sent as each step starts; the last
    /// one before the server stops for the switch is the last it hears before <see cref="Updated"/> or <see cref="Failed"/>.</summary>
    public const string Step = "step";
    /// <summary>The server was updated and is healthy: <see cref="UpdateReport.From"/>, <see cref="UpdateReport.To"/>, <see cref="UpdateReport.Took"/>.</summary>
    public const string Updated = "updated";
    /// <summary>An update failed: the step, the last lines of its output, whether it went back and whether the server is healthy. Sent after the
    /// updater has gone back, so it lands in the database it restored.</summary>
    public const string Failed = "failed";
}

/// <summary>One report from an updater (<see cref="UpdaterProtocol"/>). <see cref="Report"/> says which; each uses only its own fields.
/// Commits are full or short commit ids.</summary>
public sealed record UpdateReport(
    string Report,
    // setup
    string? Updater = null, string? Machine = null, string? Follows = null, int? EveryMinutes = null, bool? Automatic = null,
    string? TurnOnCommand = null, string? LogsCommand = null,
    // main
    int? Behind = null, int? Passed = null, string? Newest = null,
    // started, step, updated, failed
    string? From = null, string? To = null, string? Step = null, int? Took = null,
    string? Output = null, bool? WentBack = null, bool? Healthy = null,
    // step: its number out of how many (1 of 5)
    int? Number = null, int? Of = null);
