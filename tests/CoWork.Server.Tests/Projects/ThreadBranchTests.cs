namespace CoWork.Server.Tests.Projects;

/// <summary>Each thread in a project with a repository works on its own branch, named from the thread's first words and its id.</summary>
public class ThreadBranchTests
{
    [Fact]
    public async Task Delivery_ForAThreadInAProject_NamesABranchFromItsFirstWordsAndId()
    {
        await using var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "members");

        var thread = (await w.Rosa.Post(w.Channel, "@reviewer write notes about the tax step")).GetProperty("id").GetInt64();

        Assert.Equal($"cowork/write-notes-about-the-tax-{thread}", (await w.Reviewer.NextDelivery()).ThreadWorkspace!.Branch);
    }

    [Fact]
    public async Task Delivery_ForASecondThreadInTheProject_NamesItsOwnBranch()
    {
        await using var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "members");
        await w.Rosa.Post(w.Channel, "@reviewer write notes about the tax step");
        await w.Reviewer.NextDelivery();

        var second = (await w.Sam.Post(w.Channel, "@reviewer write notes about the cart")).GetProperty("id").GetInt64();

        Assert.Equal($"cowork/write-notes-about-the-cart-{second}", (await w.Reviewer.NextDelivery()).ThreadWorkspace!.Branch);
    }
}
