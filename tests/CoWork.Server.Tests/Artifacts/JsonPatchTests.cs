using System.Text.Json.Nodes;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>JSON Patch (RFC 6902), how a canvas's state changes: each operation, and a patch that can't apply changing nothing.</summary>
public class JsonPatchTests
{
    static JsonNode APlan() => JsonNode.Parse("""{"steps":[{"text":"Compare","done":true},{"text":"Tax rounding","done":false}]}""")!;
    static JsonNode Ops(string json) => JsonNode.Parse(json)!;
    static string Applied(string patch) => JsonPatch.Apply(APlan(), Ops(patch))!.ToJsonString();

    [Fact]
    public void Replace_AStepsDone_TicksIt()
    {
        Assert.Equal("""{"steps":[{"text":"Compare","done":true},{"text":"Tax rounding","done":true}]}""", Applied("""[{"op":"replace","path":"/steps/1/done","value":true}]"""));
    }

    [Fact]
    public void Add_AtTheEndOfAList_AppendsTheStep()
    {
        Assert.EndsWith("""{"text":"Tell support","done":false}]}""", Applied("""[{"op":"add","path":"/steps/-","value":{"text":"Tell support","done":false}}]"""));
    }

    [Fact]
    public void Add_AtAnIndex_InsertsBeforeIt()
    {
        Assert.StartsWith("""{"steps":[{"text":"First"}""", Applied("""[{"op":"add","path":"/steps/0","value":{"text":"First"}}]"""));
    }

    [Fact]
    public void Remove_AStep_TakesItOut()
    {
        Assert.Equal("""{"steps":[{"text":"Tax rounding","done":false}]}""", Applied("""[{"op":"remove","path":"/steps/0"}]"""));
    }

    [Fact]
    public void Move_AStep_PutsItWhereItsTold()
    {
        Assert.Equal("""{"steps":[{"text":"Tax rounding","done":false},{"text":"Compare","done":true}]}""", Applied("""[{"op":"move","from":"/steps/0","path":"/steps/1"}]"""));
    }

    [Fact]
    public void Copy_AField_LeavesTheOriginal()
    {
        Assert.Equal("""{"steps":[{"text":"Compare","done":true,"was":"Compare"},{"text":"Tax rounding","done":false}]}""", Applied("""[{"op":"copy","from":"/steps/0/text","path":"/steps/0/was"}]"""));
    }

    [Fact]
    public void Test_ThatFails_StopsThePatch()
    {
        var e = Assert.Throws<JsonPatchException>(() => Applied("""[{"op":"test","path":"/steps/1/done","value":true},{"op":"remove","path":"/steps/1"}]"""));

        Assert.Equal("Operation 0 (test /steps/1/done): /steps/1/done isn't the value the test expects.", e.Message);
    }

    [Fact]
    public void Apply_APatchThatFailsHalfway_LeavesTheDocumentAsItWas()
    {
        var plan = APlan();

        Assert.Throws<JsonPatchException>(() => JsonPatch.Apply(plan, Ops("""[{"op":"remove","path":"/steps/0"},{"op":"remove","path":"/steps/5"}]""")));

        Assert.Equal(2, plan["steps"]!.AsArray().Count);
    }

    [Fact]
    public void Apply_AnIndexPastTheEnd_SaysHowLongTheListIs()
    {
        var e = Assert.Throws<JsonPatchException>(() => Applied("""[{"op":"replace","path":"/steps/2/done","value":true}]"""));

        Assert.Equal("Operation 0 (replace /steps/2/done): the list has 2 items, so there's no item 2.", e.Message);
    }

    [Fact]
    public void Apply_NotAList_IsRefused()
    {
        Assert.Throws<JsonPatchException>(() => Applied("""{"op":"replace","path":"/steps/0/done","value":false}"""));
    }

    [Fact]
    public void Apply_AnUnknownOperation_IsRefused()
    {
        var e = Assert.Throws<JsonPatchException>(() => Applied("""[{"op":"merge","path":"/steps"}]"""));

        Assert.Contains("\"op\" is add, remove, replace, move, copy or test, not \"merge\"", e.Message);
    }

    [Fact]
    public void Parse_EscapedTokens_AreUnescaped()
    {
        Assert.Equal(["a/b", "c~d"], JsonPatch.Parse("/a~1b/c~0d"));
    }
}
