namespace CoWork.Server.Tests.Library;

/// <summary>Comparing vectors and fusing the two rankings (Library, slice 7).</summary>
public class VectorMathTests
{
    static readonly QueryVector AboutPrice = new("m", [1, 0], Related: 0.5f);
    static (long, byte[]) Card(long id, float x, float y) => (id, VectorMath.ToBlob(VectorMath.Unit([x, y])));

    [Fact]
    public void Fuse_AnItemInBothLists_ComesBeforeItemsInOneList() =>
        Assert.Equal(["b", "a", "c"], VectorMath.Fuse(["a", "b"], ["c", "b"]));

    [Fact]
    public void Fuse_ItemsAtTheSameRankInEachList_KeepTheWordsListsFirst() =>
        Assert.Equal(["a", "c"], VectorMath.Fuse(["a"], ["c"]));

    [Fact]
    public void Nearest_Candidates_ComeMostSimilarFirst() =>
        Assert.Equal([2L, 1L], Vectors.Nearest([Card(1, 3, 2), Card(2, 3, 1)], AboutPrice));

    [Fact]
    public void Nearest_ACandidateLessSimilarThanTheModelsRelated_IsLeftOut() =>
        Assert.Equal([1L], Vectors.Nearest([Card(1, 1, 0), Card(2, 1, 3)], AboutPrice));
}
