using CoWork.Contracts;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>The design guide for pages an agent shows: a standard skill file (cowork-design), also given through the cowork_design_guide tool to
/// an agent without skills.</summary>
public class DesignGuideTests
{
    [Fact]
    public void DesignSkill_StartsWithItsFrontMatter()
    {
        Assert.StartsWith("---\nname: cowork-design\ndescription: ", Skills.Design.Text);
    }

    [Fact]
    public void DesignSkill_BodyHasNoFrontMatter()
    {
        Assert.DoesNotContain("---", Skills.Design.Body[..20]);
    }

    /// <summary>Weave Fleet's own tools don't exist here.</summary>
    [Fact]
    public void DesignSkill_NamesNoWeaveFleetTool()
    {
        Assert.DoesNotContain("fleet_", Skills.Design.Text);
    }

    [Fact]
    public void DesignSkill_WritesAnEllipsisAsOneCharacter()
    {
        Assert.DoesNotContain("...", Skills.Design.Text);
    }

    [Fact]
    public void DesignSkill_SaysToShowPagesWithCoworkShow()
    {
        Assert.Contains("cowork_show", Skills.Design.Text);
    }

    [Theory]
    [InlineData("Fraunces")]
    [InlineData("Instrument Serif")]
    [InlineData("Source Serif 4")]
    [InlineData("IBM Plex Sans")]
    [InlineData("Bricolage Grotesque")]
    [InlineData("IBM Plex Mono")]
    public void DesignSkill_NamesTheFontKitsFamily(string family)
    {
        Assert.Contains($"`\"{family}\"`", Skills.Design.Body);
    }

    [Fact]
    public async Task DesignGuideTool_GivesTheSkillWithoutItsFrontMatter()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher a report I can share with finance");

        var (guide, error) = await McpCall.Tool(t.W.App, t.Token, "cowork_design_guide", new { });

        Assert.False(error);
        Assert.StartsWith("# Designing a page for CoWork", guide);
    }

    [Fact]
    public async Task DesignGuideTool_PointsAtTheFontKit()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher a report I can share with finance");

        var (guide, _) = await McpCall.Tool(t.W.App, t.Token, "cowork_design_guide", new { });

        Assert.Contains("/a/fonts/fonts.css", guide);
    }
}
