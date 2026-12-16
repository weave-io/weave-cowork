using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests;

/// <summary>
/// An embedding model for tests: each dimension is one meaning, a list of words that say it, and a text's vector counts the words it has of
/// each. So "seat price" and "€12 a seat a month" are close (both about what a seat costs) though they share only "seat", and a text with none of
/// the words is close to nothing.
/// </summary>
public sealed class FakeEmbedder : IEmbedder
{
    static readonly string[][] Meanings =
    [
        ["price", "cost", "costs", "€12", "€10", "seat", "seats", "wholesale", "discount"],        // what something costs
        ["button", "label", "says", "wording", "copy"],                                              // what the screen says
        ["refund", "refunds", "rounding", "cent"],                                                   // refunds
        ["office", "floor", "desk", "lisbon"],                                                       // where people work
    ];

    public string Model { get; init; } = "fake-meanings-1";
    public float Related => 0.5f;
    /// <summary>The texts it was asked for, in order.</summary>
    public List<string> Embedded { get; } = [];

    public float[] Embed(string text)
    {
        lock (Embedded) Embedded.Add(text);
        var words = System.Text.RegularExpressions.Regex.Split(text.ToLowerInvariant(), "[^\\p{L}\\p{N}€]+");
        return VectorMath.Unit(Meanings.Select(m => (float)words.Count(m.Contains)).ToArray());
    }

    /// <summary>A server whose embedding model is this fake (and nothing is fetched).</summary>
    public static TestApp Server(FakeEmbedder? embedder = null) =>
        new(services: s => s.AddSingleton(new Vectors(embedder ?? new FakeEmbedder())));
}

public static class VectorWorld
{
    /// <summary>The views caught up and every vector they're missing made, as the vectoriser does a moment after a change.</summary>
    public static async Task SettleVectors(this TestApp app)
    {
        await app.SettleViews();
        await app.Services.GetRequiredService<VectorFiller>().FillAsync();
    }

    /// <summary>A card about the Team plan's price that never says "price": the topic Plans and "The Team plan is €12 a seat a month".</summary>
    public static object TeamPlanPrice() => new { topics = new[] { "Plans" }, facts = new[] { "The Team plan is €12 a seat a month from 1 February." } };

    /// <summary>Every card's vector, as text, to compare one catalogue's with another's.</summary>
    public static List<string> CardVectorRows(this TestApp app)
    {
        using var c = app.Sql();
        return Dapper.SqlMapper.Query<string>(c, "SELECT card_n || ':' || model || ':' || hex(vector) FROM catalogue_vectors ORDER BY card_n").ToList();
    }
}
