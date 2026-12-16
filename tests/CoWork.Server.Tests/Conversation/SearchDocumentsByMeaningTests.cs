using static CoWork.Server.Tests.Conversation.SearchDocumentsTests;

namespace CoWork.Server.Tests.Conversation;

/// <summary>Search's documents group by meaning (Library, slice 7): a document's latest named version has a vector, and a search finds it by
/// what it means as well as by its words, only where its channel lets the searcher see it.</summary>
public class SearchDocumentsByMeaningTests
{
    [Fact]
    public async Task Search_ForWordsADocumentLacksButMeans_FindsItInTheDocumentsGroup()
    {
        await using var w = await PackagingV3NamedByRosa(FakeEmbedder.Server());
        await w.App.SettleVectors();

        var r = await Find(w.Sam, "seat cost");

        Assert.Equal(new[] { w.Document }, CanvasesFound(r));
    }

    [Fact]
    public async Task Search_ByMeaning_ForADocumentInAPrivateChannelTheSearcherIsntIn_LeavesItOut()
    {
        var (w, _) = await PackagingV3AndAPrivateDiscountLadder(FakeEmbedder.Server());
        await using var _w = w;
        await w.App.SettleVectors();

        var r = await Find(w.Sam, "seat cost");

        Assert.Equal(new[] { w.Document }, CanvasesFound(r));
    }

    [Fact]
    public async Task Search_ByMeaning_ForADocumentInAPrivateChannelTheSearcherIsIn_FindsIt()
    {
        var (w, ladder) = await PackagingV3AndAPrivateDiscountLadder(FakeEmbedder.Server());
        await using var _w = w;
        await w.App.SettleVectors();

        var r = await Find(w.Alex, "wholesale cost");

        Assert.Contains(ladder, CanvasesFound(r));
    }

    [Fact]
    public async Task DocumentVector_AfterANewerVersionIsNamed_IsMadeFromThatVersionsWords()
    {
        await using var w = await PackagingV3NamedByRosa(FakeEmbedder.Server());
        await w.App.SettleVectors();
        await Change(w, w.Rosa, "Team seats are €12 a month, billed yearly.", "Refunds go back to the card.");
        await NameAVersion(w.Rosa, w.Document, "Refunds");
        await w.App.SettleVectors();

        var r = await Find(w.Sam, "rounding");

        Assert.Equal(new[] { w.Document }, CanvasesFound(r));
    }
}
