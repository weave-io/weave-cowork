using CoWork.Contracts;
using CoWork.Runner.Acp;
using CoWork.Runner.Tests.Support;

namespace CoWork.Runner.Tests.Sandboxing;

/// <summary>A sandbox's home gets CoWork's skills where Claude Code, Codex and OpenCode look for them.</summary>
public class SandboxHomeTests : IDisposable
{
    readonly string _home = Path.Combine(Path.GetTempPath(), $"cowork-sb-{Guid.NewGuid():N}");
    public SandboxHomeTests() { Directory.CreateDirectory(_home); }
    public void Dispose() { try { Directory.Delete(_home, recursive: true); } catch { } }

    [Fact]
    public void Install_InASandboxHome_PutsTheSkillWhereClaudeCodeCodexAndOpenCodeLook()
    {
        var files = HarnessSkills.Install(_home);

        Assert.Equal(new[] { Path.Combine(_home, ".claude", "skills", "cowork-design", "SKILL.md"), Path.Combine(_home, ".agents", "skills", "cowork-design", "SKILL.md") }, files);
    }

    [Fact]
    public void Install_InASandboxHome_WritesTheSkillsTextInEachPlace()
    {
        var files = HarnessSkills.Install(_home);

        Assert.All(files, f => Assert.Equal(Skills.Design.Text, File.ReadAllText(f)));
    }

    [Fact]
    public void Install_InASandboxHome_StartsTheSkillWithItsName()
    {
        var files = HarnessSkills.Install(_home);

        Assert.StartsWith("---\nname: cowork-design\n", File.ReadAllText(files[0]));
    }

    [Fact]
    public void Install_OverAChangedText_WritesTheSkillsTextAgain()
    {
        var files = HarnessSkills.Install(_home);
        File.WriteAllText(files[1], "an older text");

        HarnessSkills.Install(_home);

        Assert.Equal(Skills.Design.Text, File.ReadAllText(files[1]));
    }
}
