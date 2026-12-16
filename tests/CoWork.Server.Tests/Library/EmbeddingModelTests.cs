using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Library;

/// <summary>
/// The embedding model the server runs (Library, slice 7), the real one: its files are fetched once into <c>COWORK_TEST_MODELS</c> (CI keeps them
/// between runs by their SHA-256) or ~/.cache/cowork-models, checked like the server checks them.
/// </summary>
public class EmbeddingModelTests
{
    static readonly Lazy<Task<string>> Models = new(async () =>
    {
        var folder = Environment.GetEnvironmentVariable("COWORK_TEST_MODELS") is { Length: > 0 } f ? f
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache", "cowork-models");
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        await ModelFiles.EnsureAsync(folder, EmbeddingModel.BgeSmall, http, null, default);
        return folder;
    });

    /// <summary>What the model's own tokenizer (Hugging Face's tokenizers, from its tokenizer.json) gives for each text, 16 December 2026.</summary>
    public static TheoryData<string, int[]> TheModelsOwnTokenizer => new()
    {
        { "€12 a seat a month", [101, 1574, 12521, 1037, 2835, 1037, 3204, 102] },
        { "Café naïve résumé", [101, 7668, 15743, 13746, 102] },
        { "Packaging v3 sign-off: \"Move to Team\"", [101, 14793, 1058, 2509, 3696, 1011, 2125, 1024, 1000, 2693, 2000, 2136, 1000, 102] },
        { "日本語 text", [101, 1864, 1876, 1950, 3793, 102] },
        { "unaffordable antidisestablishmentarianism", [101, 14477, 4246, 8551, 3085, 3424, 10521, 4355, 7875, 13602, 3672, 12199, 2964, 102] },
        { "Ünïcödé​ zero\u0007width  tabs\tand\nnewlines", [101, 27260, 5717, 9148, 11927, 2232, 21628, 2015, 1998, 2047, 12735, 102] },
        { "emoji 🚀 rocket", [101, 7861, 29147, 2072, 100, 7596, 102] },
        { new string('x', 120), [101, 100, 102] },
    };

    [Theory]
    [MemberData(nameof(TheModelsOwnTokenizer))]
    public async Task WordPiece_WithTheModelsVocabulary_GivesTheIdsTheModelsOwnTokenizerGives(string text, int[] ids)
    {
        var tokens = WordPiece.FromFile(Path.Combine(ModelFiles.Folder(await Models.Value, EmbeddingModel.BgeSmall), EmbeddingModel.BgeSmall.Vocabulary.Name));

        Assert.Equal(ids, tokens.Encode(text));
    }

    [Fact]
    public async Task CatalogueSearch_WithTheRealModel_FindsTheSeatPriceCardAndNotOneAboutSomethingElse()
    {
        var app = new TestApp(settings: new Dictionary<string, string> { [TestApp.VectorsSetting] = "on", ["COWORK_LIBRARY__MODELS"] = await Models.Value });
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher settle the Team plan's packaging", await TeamAgentWorld.ResearcherInCheckoutApp(existing: app));
        await t.W.LibraryOn();
        await t.ResolveWithCard(VectorWorld.TeamPlanPrice(), title: "Packaging v3 sign-off");
        await using var office = await ResearcherThread.StartedBy(w => w.Sam, "@researcher where are we moving to?", t.W);
        await office.ResolveWithCard(new { topics = new[] { "Facilities" }, facts = new[] { "The Lisbon office moves to the third floor in March." } }, title: "Office move");
        await app.Services.GetRequiredService<Vectors>().Ready.WaitAsync(TimeSpan.FromSeconds(60));
        await app.SettleVectors();

        var (found, _) = await t.CatalogueSearch(new { query = "seat price" });

        Assert.Matches("^1 card for \"seat price\":\n- card-[0-9a-f]{10}: “Packaging v3 sign-off”", found);
    }
}
