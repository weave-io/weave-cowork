using System.Text.Json.Nodes;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>The subset of JSON Schema a canvas kind declares: what it checks, in words a person or an agent can act on, and that a schema using
/// anything outside it is reported, so no declaration goes unchecked.</summary>
public class CanvasSchemaTests
{
    static readonly JsonNode PlanState = JsonNode.Parse("""
        {"type":"object","required":["steps"],"additionalProperties":false,"properties":{
          "steps":{"type":"array","maxItems":2,"items":{"$ref":"#/$defs/step"}}},
         "$defs":{"step":{"type":"object","required":["text","done"],"additionalProperties":false,"properties":{
          "text":{"type":"string","minLength":1,"maxLength":12},"owner":{"type":"string","pattern":"^[a-z]+$"},"done":{"type":"boolean"}}}}}
        """)!;
    static string? Check(string json) => CanvasSchema.Check(PlanState, JsonNode.Parse(json));

    [Fact]
    public void Check_AValidPlan_IsFine()
    {
        Assert.Null(Check("""{"steps":[{"text":"Tax rounding","owner":"rosa","done":false}]}"""));
    }

    [Theory]
    [InlineData("""{"steps":[{"text":"Tax","done":"yes"}]}""", "/steps/0/done: should be a boolean")]
    [InlineData("""{"steps":[{"text":"Tax"}]}""", "/steps/0: needs \"done\"")]
    [InlineData("""{"steps":[{"text":"","done":true}]}""", "/steps/0/text: at least 1 character")]
    [InlineData("""{"steps":[{"text":"Tax rounding again","done":true}]}""", "/steps/0/text: at most 12 characters")]
    [InlineData("""{"steps":[{"text":"Tax","done":true,"colour":"red"}]}""", "/steps/0: has \"colour\", which isn't one of its fields")]
    [InlineData("""{"steps":[{"text":"Tax","owner":"Rosa!","done":true}]}""", "/steps/0/owner: should match ^[a-z]+$")]
    [InlineData("""{"steps":[{"text":"A","done":true},{"text":"B","done":true},{"text":"C","done":true}]}""", "/steps: at most 2 items")]
    [InlineData("""[]""", "the value: should be an object")]
    public void Check_APlanThatBreaksTheSchema_SaysWhereAndWhy(string plan, string why)
    {
        Assert.Equal(why, Check(plan));
    }

    [Fact]
    public void Check_AnEnum_ListsWhatItMayBe()
    {
        Assert.Equal("the value: should be one of \"todo\", \"done\"", CanvasSchema.Check(JsonNode.Parse("""{"enum":["todo","done"]}"""), JsonNode.Parse("\"doing\"")));
    }

    [Fact]
    public void Check_AnIntegerAgainstItsRange_IsChecked()
    {
        Assert.Equal("the value: at most 5", CanvasSchema.Check(JsonNode.Parse("""{"type":"integer","maximum":5}"""), JsonNode.Parse("7")));
    }

    [Fact]
    public void Unsupported_TheSubset_IsNothing()
    {
        Assert.Empty(CanvasSchema.Unsupported(PlanState));
    }

    [Fact]
    public void Unsupported_AKeywordCoWorkDoesntCheck_IsReported()
    {
        Assert.Equal(["/properties/name: \"oneOf\" isn't checked by CoWork"], CanvasSchema.Unsupported(JsonNode.Parse("""{"type":"object","properties":{"name":{"oneOf":[{"type":"string"}]}}}""")));
    }

    [Fact]
    public void Unsupported_ARefOutsideTheSchema_IsReported()
    {
        Assert.Equal(["the value: \"$ref\" points into the same schema's \"$defs\""], CanvasSchema.Unsupported(JsonNode.Parse("""{"$ref":"https://example.com/plan.json"}""")));
    }
}
