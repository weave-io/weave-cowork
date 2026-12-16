namespace CoWork.Server.Tests.Agents.Memory;

/// <summary>Memory's rules (Agents; memory, slice 1): what may be kept, how long a learned memory lasts, and when two memories are the same lesson.</summary>
public class MemoryRulesTests
{
    static long Day(int d) => new DateTimeOffset(2026, 12, d, 10, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();

    [Theory]
    [InlineData("-----BEGIN OPENSSH PRIVATE KEY----- b3BlbnNzaC1rZXktdjEAAAAA")]
    [InlineData("Slack posts with xoxb-123456789012-abcdefghij")]
    [InlineData("The AWS key AKIAIOSFODNN7EXAMPLE works for staging")]
    [InlineData("Clone from https://ci:s3cretPass@git.lumen.example/app.git")]
    [InlineData("api_key=4f8a9b2c3d4e5f6a for the tax sandbox")]
    public void LooksLikeASecret_AKeyATokenOrAPassword_IsTrue(string text) => Assert.True(MemoryRules.LooksLikeASecret(text));

    [Theory]
    [InlineData("Migrations are numbered by hand: check main's last number after a rebase.")]
    [InlineData("Ask for the deploy token in #ops; never paste it in a thread.")]
    [InlineData("Commit 4f2c9e1 moved the refunds code to src/refunds.")]
    public void LooksLikeASecret_AnOrdinaryLesson_IsFalse(string text) => Assert.False(MemoryRules.LooksLikeASecret(text));

    [Fact]
    public void DaysLeft_ALearnedMemory_CountsOnlyDaysOfUseAfterItWasSaved()
    {
        var left = MemoryRules.DaysLeft(7, Day(10), ["2026-12-09", "2026-12-10", "2026-12-11", "2026-12-14"]);

        Assert.Equal(5, left);
    }

    [Fact]
    public void DaysLeft_AToldMemory_NeverRunsOut() => Assert.Null(MemoryRules.DaysLeft(null, Day(10), ["2026-12-11"]));

    [Fact]
    public void IsExpired_AfterMoreDaysOfUseThanItsLifetime_IsTrue() => Assert.True(MemoryRules.IsExpired(-1));

    [Fact]
    public void IsExpired_OnItsLastDayOfUse_IsFalse() => Assert.False(MemoryRules.IsExpired(0));

    [Theory]
    [InlineData(7, 14)]
    [InlineData(28, 56)]
    [InlineData(56, 56)]
    public void Relearned_LastsTwiceAsLongUpToFiftySixDays(int before, int after) => Assert.Equal(after, MemoryRules.Relearned(before));

    [Fact]
    public void Similarity_TheSameLessonInOtherWords_IsTheSameLesson() =>
        Assert.True(MemoryText.Similarity("Migrations are numbered by hand: check main's last migration number after a rebase.",
            "Migration numbers clash after a rebase: check main's last number by hand.") >= MemoryText.SameLesson);

    [Fact]
    public void Similarity_DifferentLessons_AreNotTheSameLesson() =>
        Assert.True(MemoryText.Similarity("Paylane's test mode refuses refunds under 0.50.", "CI runs the server tests in four shards.") < MemoryText.SameLesson);

    [Fact]
    public void Problem_MoreThanFourHundredCharacters_SaysHowLongItIs() =>
        Assert.StartsWith("A memory is 400 characters at most (this one is 401)", MemoryRules.Problem(new string('x', 401)));
}
