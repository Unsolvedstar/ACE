using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using AcmeHR.Application.Agents;
using AcmeHR.Infrastructure.Agents;
using Microsoft.Extensions.Options;
using Xunit;

namespace AcmeHR.Infrastructure.Tests.Agents;

public class OllamaAiProviderTests
{
    // Tuned empirically against a real local llama3.2 - see OllamaAiProvider.LooksLikeActionRequest.
    // Small models are heavily biased toward calling *some* tool whenever tools are offered at
    // all, regardless of the system prompt, so this gate decides whether to offer tools in the
    // first place rather than trying to prompt the model out of that bias.
    [Theory]
    [InlineData("In one short sentence, what is the single task on this board about and when is it due?", false)]
    [InlineData("How many tasks are on this board in total?", false)]
    [InlineData("What's the status of the handrail task?", false)]
    [InlineData("Who is working on the gloves task?", false)]
    [InlineData("Is anything overdue?", false)]
    [InlineData("Hi there, how are you?", false)]
    [InlineData("Create a new task called 'Order replacement PPE gloves' due 2026-09-15.", true)]
    [InlineData("Can you move the handrail task to done?", true)]
    [InlineData("Please assign the gloves task to HR Admin.", true)]
    [InlineData("Change the due date on the handrail task to next Friday.", true)]
    [InlineData("Mark the handrail task complete.", true)]
    [InlineData("Reschedule the gloves task.", true)]
    [InlineData("Set the gloves task status to in progress.", true)]
    public void LooksLikeActionRequest_ClassifiesQuestionsAndActionsCorrectly(string message, bool expected)
    {
        Assert.Equal(expected, OllamaAiProvider.LooksLikeActionRequest(message));
    }

    private static readonly Guid MemberId = Guid.NewGuid();

    private static readonly AiBoardContext Board = new(
        Guid.NewGuid(), "Site Safety Board", [new AiBoardMemberContext(MemberId, "Thabo Dlamini", "Artisan")], []);

    /// <summary>Stands in for the local model. Without an answer, nothing is listening at its address.</summary>
    private sealed class LocalModel(string? messageJson = null) : HttpMessageHandler
    {
        public JsonElement Asked { get; private set; }

        public OllamaAiProvider Provider => new(
            new HttpClient(this) { BaseAddress = new Uri("http://localhost:11434") }, Options.Create(new AiProviderSettings()));

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked = JsonSerializer.Deserialize<JsonElement>(await request.Content!.ReadAsStringAsync(cancellationToken));
            return messageJson is null
                ? throw new HttpRequestException("Connection refused")
                : new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent($$"""{"message":{{messageJson}}}""", Encoding.UTF8, "application/json"),
                };
        }
    }

    [Fact]
    public async Task Model_IsToldWhichDayItIs()
    {
        var model = new LocalModel("""{"role":"assistant","content":"Nothing is overdue."}""");

        await model.Provider.GetChatResponseAsync(new AiChatRequest(Board, [], "Is anything overdue?", ToolsEnabled: true));

        var instructions = model.Asked.GetProperty("messages")[0].GetProperty("content").GetString();
        Assert.Contains($"Today is {DateTime.UtcNow.ToString("dddd yyyy-MM-dd", CultureInfo.InvariantCulture)}.", instructions);
    }

    [Theory]
    [InlineData("""{"role":"assistant","content":"Nothing is overdue."}""", "Nothing is overdue.", 0)]
    [InlineData("""{"role":"assistant","content":"","tool_calls":[{"function":{"name":"CreateTask","arguments":{"title":"Order gloves"}}}]}""", "On it — I've proposed that action.", 1)]
    [InlineData("""{"role":"assistant","content":""}""", "I couldn't come up with an answer. Could you say it in other words?", 0)]
    public async Task Answer_AlwaysSaysSomething(string messageJson, string expectedReply, int expectedActions)
    {
        var answer = await new LocalModel(messageJson).Provider.GetChatResponseAsync(
            new AiChatRequest(Board, [], "Create a task to order gloves", ToolsEnabled: true));

        Assert.Equal((expectedReply, expectedActions, false), (answer.ReplyText, answer.ProposedToolCalls.Count, answer.IsError));
    }

    [Fact]
    public async Task ModelThatIsOffline_IsReportedAsAnError()
    {
        var answer = await new LocalModel().Provider.GetChatResponseAsync(
            new AiChatRequest(Board, [], "Is anything overdue?", ToolsEnabled: true));

        Assert.True(answer.IsError);
        Assert.StartsWith("I couldn't reach the local model at http://localhost:11434", answer.ReplyText);
    }

    [Fact]
    public async Task Suggestion_IsReadEvenIfSomePartsAreNotKnown()
    {
        var suggestionJson = JsonSerializer.Serialize($$"""
            {"suggestedAssigneeEmployeeId":"{{MemberId}}","suggestedAssigneeReason":"Has time.","suggestedDueDate":"none",
             "suggestedDueDateReason":null,"suggestedPriorityLabel":"Normal","suggestedPriorityReason":null}
            """);

        var suggestion = await new LocalModel($$"""{"role":"assistant","content":{{suggestionJson}}}""").Provider
            .SuggestTaskFieldsAsync(new AiTaskSuggestionRequest(Board, "Order gloves", null));

        Assert.Equal(new AiTaskSuggestion(MemberId, "Has time.", null, null, "Normal", null), suggestion);
    }
}
