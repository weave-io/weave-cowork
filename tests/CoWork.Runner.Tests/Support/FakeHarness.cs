namespace CoWork.Runner.Tests.Support;

/// <summary>The fake harness that speaks ACP (fake_acp_agent.py, for tests only). What it does depends on the prompt: ECHO echoes it, WHERE
/// says where the harness session and its process are, MCPS lists the MCP servers it was given, PERMISSION asks for permission,
/// WRITE:&lt;name&gt; writes a file in the harness session's folder, anything else streams text and one tool row.</summary>
public static class FakeHarness
{
    static string Script => Path.Combine(AppContext.BaseDirectory, "fake_acp_agent.py");

    /// <summary>The harness command that starts it.</summary>
    public static string[] Command() => new[] { "python3", "-I", Script };

    /// <summary>The harness command for a harness that takes MCP servers over HTTP.</summary>
    public static string[] CommandThatTakesMcpOverHttp() => new[] { "env", "FAKE_MCP_HTTP=1", "python3", "-I", Script };

    /// <summary>One field of what WHERE answers ("WHERE cwd=… data=… pid=…", with LOADED after a loaded harness session).</summary>
    public static string Field(string said, string name) =>
        said.Split(' ').First(p => p.StartsWith(name + "=")).Split('=', 2)[1].Replace("LOADED", "");

    /// <summary>What WHERE says for the harness's data folder when the runner sets none: the runner's own, or "-" when it has none.</summary>
    public static string TheRunnersOwnDataHome()
    {
        var inherited = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        return string.IsNullOrEmpty(inherited) ? "-" : inherited;
    }
}
