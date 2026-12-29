using AcmeHR.Application.Workflows;

namespace AcmeHR.Infrastructure.Tests.Workflows;

public class WorkflowValidatorTests
{
    private static bool Accepts(string graphJson) =>
        new UpdateWorkflowRequestValidator().Validate(new UpdateWorkflowRequest("Test", null, graphJson)).IsValid;

    [Theory]
    [InlineData("""{"nodes":[],"edges":[]}""")]
    [InlineData("""{"nodes":[{"id":"a","type":"code","position":{"x":0,"y":0},"data":{"code":"return 1;"}}],"edges":[]}""")]
    [InlineData("""{"Nodes":[{"Id":"a","Type":"code","Position":{"x":0,"y":0},"Data":{}}],"Edges":[{"Id":"e","Source":"a","Target":"b"}]}""")]
    public void Graph_ThatCanBeRun_IsAccepted(string graphJson) => Assert.True(Accepts(graphJson));

    // Saving one of these used to go well, and opening it again to end in an error.
    [Theory]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("5")]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("""{"nodes":[null],"edges":[]}""")]
    [InlineData("""{"nodes":[{"id":"a","type":"code","position":{"x":0,"y":0}}],"edges":[]}""")]
    [InlineData("""{"nodes":[{"id":"a","type":"x","data":{}},{"id":"a","type":"y","data":{}}],"edges":[]}""")]
    [InlineData("""{"nodes":[],"edges":[{"id":"e"}]}""")]
    public void AnythingElse_IsRefused(string graphJson) => Assert.False(Accepts(graphJson));

    // Each run records the id and the type of its steps, and has only so much room for them.
    [Theory]
    [InlineData(100, 50, true)]
    [InlineData(101, 50, false)]
    [InlineData(100, 51, false)]
    public void Step_HasToFitIntoTheRecordOfARun(int idLength, int typeLength, bool expected)
    {
        var step = $$"""{"id":"{{new string('i', idLength)}}","type":"{{new string('t', typeLength)}}","data":{} }""";

        Assert.Equal(expected, Accepts($$"""{"nodes":[{{step}}],"edges":[]}"""));
    }
}
