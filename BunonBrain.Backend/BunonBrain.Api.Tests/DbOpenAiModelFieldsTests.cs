using System.Collections.Concurrent;
using System.Net;
using System.Text.Json.Nodes;
using BunonBrain.Infrastructure.Documents;
using Microsoft.Extensions.DependencyInjection;

namespace BunonBrain.Api.Tests;

/// <summary>
/// Newer OpenAI models refuse <c>max_tokens</c> (they take <c>max_completion_tokens</c>) and any
/// <c>temperature</c> but the default, with a 400 that names the field. The language model set in
/// Settings → AI (Excel AI, Documents, Inbox, Medical insights) must still answer: the client sends the
/// field the model takes and remembers it. Fake endpoint only; no network.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class DbOpenAiModelFieldsTests : IAsyncLifetime
{
    private const string StrictHost = "strict-llm.fake-openai.invalid";
    private const string StrictModel = "strict-new-model";

    private readonly PostgresStack _stack;
    private DbApiFactory _api = null!;
    private readonly ConcurrentQueue<JsonObject> _bodies = new();

    public DbOpenAiModelFieldsTests(PostgresStack stack) { _stack = stack; }

    public Task InitializeAsync()
    {
        _api = DbApiFactory.Custom(_stack.ConnectionStringFor(PostgresStack.LocalDatabase), new()
        {
            ["RAG_EMBEDDING_PROVIDER"] = "local",
            ["LLM_PROVIDER"] = "openai",
            ["LLM_MODEL"] = StrictModel,
            ["LLM_BASE_URL"] = "https://" + StrictHost,
            ["LLM_API_KEY"] = "sk-strict-test",
        });
        // Answers like OpenAI does for such a model.
        _api.Http.Fake(StrictHost, "/v1/chat/completions", (_, body) =>
        {
            var o = JsonNode.Parse(body)!.AsObject();
            _bodies.Enqueue(o);
            if (o.ContainsKey("max_tokens"))
                return OutboundHttpGuard.Json("""{"error":{"message":"Unsupported parameter: 'max_tokens' is not supported with this model. Use 'max_completion_tokens' instead.","type":"invalid_request_error","param":"max_tokens","code":"unsupported_parameter"}}""", HttpStatusCode.BadRequest);
            if (o["temperature"] is { } t && t.GetValue<double>() != 1)
                return OutboundHttpGuard.Json("""{"error":{"message":"Unsupported value: 'temperature' does not support 0 with this model. Only the default (1) value is supported.","type":"invalid_request_error","param":"temperature","code":"unsupported_value"}}""", HttpStatusCode.BadRequest);
            return OutboundHttpGuard.Json("""{"choices":[{"message":{"role":"assistant","content":"{\"ok\":true}"}}],"usage":{"prompt_tokens":12,"completion_tokens":5}}""");
        });
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _api.DisposeAsync();

    [Fact]
    public async Task A_model_that_refuses_max_tokens_and_temperature_still_answers_and_the_fix_is_remembered()
    {
        var ai = _api.Services.GetRequiredService<DocumentAiClient>();
        var ctx = new AiCallContext(null, null, null, null);

        var first = await ai.CallAsync("test", "Answer in JSON.", "Return ok.", null, 200, ctx, CancellationToken.None);
        Assert.True(first.Json["ok"]!.GetValue<bool>());
        Assert.Equal(StrictModel, first.Model);

        // max_tokens refused, then temperature refused, then the request the model takes.
        var sent = _bodies.ToArray();
        Assert.Equal(3, sent.Length);
        Assert.True(sent[0].ContainsKey("max_tokens"));
        Assert.True(sent[1].ContainsKey("max_completion_tokens") && sent[1].ContainsKey("temperature"));
        Assert.False(sent[2].ContainsKey("temperature") || sent[2].ContainsKey("max_tokens"));
        Assert.Equal(200, sent[2]["max_completion_tokens"]!.GetValue<int>());

        // The next question goes out right the first time.
        await ai.CallAsync("test", "Answer in JSON.", "Return ok.", null, 200, ctx, CancellationToken.None);
        Assert.Equal(4, _bodies.Count);
    }

    [Fact]
    public void The_first_request_takes_max_completion_tokens_on_OpenAI_and_max_tokens_elsewhere()
    {
        var openAi = new JsonObject();
        OpenAiChatParams.Apply(openAi, "https://api.openai.com", "first-choice-model", 100);
        Assert.Equal(100, openAi["max_completion_tokens"]!.GetValue<int>());
        Assert.Equal(0, openAi["temperature"]!.GetValue<int>());
        Assert.False(openAi.ContainsKey("max_tokens"));

        var other = new JsonObject();
        OpenAiChatParams.Apply(other, "https://llm.example.invalid", "first-choice-model", 100);
        Assert.Equal(100, other["max_tokens"]!.GetValue<int>());

        // A compatible server that wants max_tokens back gets it; an unrelated 400 changes nothing.
        Assert.True(OpenAiChatParams.Learn("https://api.openai.com", "first-choice-model", """{"error":{"param":"max_completion_tokens"}}"""));
        var back = new JsonObject();
        OpenAiChatParams.Apply(back, "https://api.openai.com", "first-choice-model", 100);
        Assert.True(back.ContainsKey("max_tokens"));
        Assert.False(OpenAiChatParams.Learn("https://api.openai.com", "first-choice-model", """{"error":{"param":"messages"}}"""));
        Assert.False(OpenAiChatParams.Learn("https://api.openai.com", "first-choice-model", "not json"));
    }
}
