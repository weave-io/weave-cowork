using ServerProjects = CoWork.Server.Projects;

namespace CoWork.Server.Tests.Projects;

/// <summary>A thread's slug (its branch's name): its first words and its id.</summary>
public class ThreadSlugTests
{
    [Theory]
    [InlineData("@reviewer fix rounding in refunds", 12, "fix-rounding-in-refunds-12")]
    [InlineData("@reviewer What does src/tax.ts do?", 7, "what-does-src-tax-ts-7")]
    [InlineData("@reviewer ???", 9, "thread-9")]
    public void Slug_OfAThreadsFirstPost_IsItsFirstWordsAndItsId(string post, long id, string slug)
    {
        Assert.Equal(slug, ServerProjects.Slug(post, id));
    }

    [Fact]
    public void Slug_OfLongWords_IsShorterThanFiftyCharacters()
    {
        var slug = ServerProjects.Slug(new string('a', 30) + " " + new string('b', 30), 5);

        Assert.True(slug.Length < 50);
    }
}
