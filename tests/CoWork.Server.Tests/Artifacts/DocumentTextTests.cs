using System.Text.Json.Nodes;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>A document's text read and written by the server, without a browser: it must be the same document the browser's editor makes.
/// The fixtures (Fixtures/documents) were made by the browser's own libraries (web/scripts/document-fixtures.mjs): the split payments spec as
/// prosemirror-markdown parses it (.json) and as y-prosemirror writes it into a Yjs document (.yjs), and split.ts as y-codemirror.next keeps it.</summary>
public class DocumentTextTests
{
    static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", "documents", name);
    static string SpecMarkdown => File.ReadAllText(Fixture("split-payments.md"));
    static JsonNode SpecAsTheBrowserParsesIt => JsonNode.Parse(File.ReadAllText(Fixture("split-payments.json")))!;
    static byte[] SpecAsTheBrowserWroteIt => File.ReadAllBytes(Fixture("split-payments.yjs"));

    [Fact]
    public void ParseMarkdown_TheSplitPaymentsSpec_ReadsItAsTheBrowsersEditorDoes()
    {
        var doc = DocumentText.ParseMarkdown(SpecMarkdown);

        Assert.True(JsonNode.DeepEquals(SpecAsTheBrowserParsesIt, doc.ToJson()), doc.ToJson().ToJsonString());
    }

    [Fact]
    public void Read_ADocumentTheBrowserWrote_GivesTheDocumentItShows()
    {
        var doc = DocumentText.Read(SpecAsTheBrowserWroteIt);

        Assert.True(JsonNode.DeepEquals(SpecAsTheBrowserParsesIt, doc.ToJson()), doc.ToJson().ToJsonString());
    }

    [Fact]
    public void FromMarkdown_TheSplitPaymentsSpec_MakesTheDocumentTheBrowserWouldHaveMade()
    {
        var state = DocumentText.FromMarkdown(SpecMarkdown);

        var doc = DocumentText.Read(state);
        Assert.True(JsonNode.DeepEquals(SpecAsTheBrowserParsesIt, doc.ToJson()), doc.ToJson().ToJsonString());
    }

    [Fact]
    public void Markdown_OfADocumentTheBrowserWrote_ReadsBackAsTheSameDocument()
    {
        var markdown = DocumentText.Markdown(SpecAsTheBrowserWroteIt);

        var doc = DocumentText.ParseMarkdown(markdown);
        Assert.True(JsonNode.DeepEquals(SpecAsTheBrowserParsesIt, doc.ToJson()), markdown);
    }

    [Fact]
    public void Markdown_OfTheSplitPaymentsSpec_WritesItsHeadingsListsAndMarksAsMarkdown()
    {
        var markdown = DocumentText.Markdown(SpecAsTheBrowserWroteIt);

        Assert.Contains("## Who pays what", markdown);
        Assert.Contains("- A third of 10.00 is 3.33, so *one cent* has to go somewhere:\n  - the **first** card takes it.", markdown);
        Assert.Contains("[the retry notes](https://docs.lumen.test/retry \"Retry notes\")", markdown);
        Assert.Contains("> Refunds go back to the cards in the same proportions, newest card first.", markdown);
    }

    [Fact]
    public void Markdown_OfTextThatLooksLikeMarkup_EscapesIt()
    {
        var doc = DocNode.Block("doc", [DocNode.Block("paragraph", [DocNode.TextOf("# 2 * 3 is [six]")])]);

        var markdown = DocumentText.ToMarkdown(doc);

        Assert.Equal("\\# 2 \\* 3 is \\[six\\]\n", markdown);
    }

    static string TableMarkdown => File.ReadAllText(Fixture("refunds-table.md"));
    static JsonNode TableAsTheBrowserParsesIt => JsonNode.Parse(File.ReadAllText(Fixture("refunds-table.json")))!;
    static byte[] TableAsTheBrowserWroteIt => File.ReadAllBytes(Fixture("refunds-table.yjs"));

    [Fact]
    public void ParseMarkdown_APipeTable_ReadsItAsTheBrowsersEditorDoes()
    {
        var doc = DocumentText.ParseMarkdown(TableMarkdown);

        Assert.True(JsonNode.DeepEquals(TableAsTheBrowserParsesIt, doc.ToJson()), doc.ToJson().ToJsonString());
    }

    [Fact]
    public void Read_ATableTheBrowserWrote_GivesTheTableItShows()
    {
        var doc = DocumentText.Read(TableAsTheBrowserWroteIt);

        Assert.True(JsonNode.DeepEquals(TableAsTheBrowserParsesIt, doc.ToJson()), doc.ToJson().ToJsonString());
    }

    [Fact]
    public void FromMarkdown_APipeTable_MakesTheTableTheBrowserWouldHaveMade()
    {
        var doc = DocumentText.Read(DocumentText.FromMarkdown(TableMarkdown));

        Assert.True(JsonNode.DeepEquals(TableAsTheBrowserParsesIt, doc.ToJson()), doc.ToJson().ToJsonString());
    }

    [Fact]
    public void Markdown_OfATable_WritesItBackAsAPipeTable()
    {
        var markdown = DocumentText.Markdown(TableAsTheBrowserWroteIt);

        Assert.Contains("| Order | Customer | Amount | Tax |\n| :--- | :---: | ---: | --- |\n| LL-1042 | Rosa Delgado | €48.00 | €8.33 |\n| LL-1043 | Sam \\| Okafor | **€12.50** | `€2.17` |", markdown);
    }

    [Fact]
    public void Markdown_OfATable_ReadsBackAsTheSameTable()
    {
        var doc = DocumentText.ParseMarkdown(DocumentText.Markdown(TableAsTheBrowserWroteIt));

        Assert.True(JsonNode.DeepEquals(TableAsTheBrowserParsesIt, doc.ToJson()), doc.ToJson().ToJsonString());
    }

    [Fact]
    public void Code_ADocumentTheBrowserWrote_GivesItsText()
    {
        var text = DocumentText.Code(File.ReadAllBytes(Fixture("split.ts.yjs")));

        Assert.Equal(File.ReadAllText(Fixture("split.ts")), text);
    }

    [Fact]
    public void FromCode_ThenCode_GivesTheSameText()
    {
        var source = File.ReadAllText(Fixture("split.ts"));

        var text = DocumentText.Code(DocumentText.FromCode(source));

        Assert.Equal(source, text);
    }
}
