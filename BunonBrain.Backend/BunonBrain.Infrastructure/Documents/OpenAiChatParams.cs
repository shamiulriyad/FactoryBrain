using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BunonBrain.Infrastructure.Documents;

/// <summary>
/// The sampling and length fields of an OpenAI-style <c>/v1/chat/completions</c> body, per model.
/// Newer OpenAI models refuse <c>max_tokens</c> (they take <c>max_completion_tokens</c>) and any
/// <c>temperature</c> but the default; older models and some OpenAI-compatible servers want the
/// opposite. The first choice is <c>max_completion_tokens</c> on api.openai.com (every current
/// OpenAI chat model takes it) and <c>max_tokens</c> elsewhere, with <c>temperature</c> 0. When the
/// server answers 400 naming one of those fields, <see cref="Learn"/> remembers the fix for that
/// server and model, and the caller sends the request once more.
/// </summary>
public static class OpenAiChatParams
{
    private sealed record Choice(bool MaxCompletionTokens, bool Temperature);

    private static readonly ConcurrentDictionary<string, Choice> Learned = new(StringComparer.Ordinal);

    private static string Key(string baseUrl, string model) => baseUrl.TrimEnd('/').ToLowerInvariant() + "|" + model;

    private static Choice Current(string baseUrl, string model) =>
        Learned.TryGetValue(Key(baseUrl, model), out var c) ? c
            : new Choice(MaxCompletionTokens: IsOpenAi(baseUrl), Temperature: true);

    private static bool IsOpenAi(string baseUrl) =>
        Uri.TryCreate(baseUrl, UriKind.Absolute, out var u) && u.Host.Equals("api.openai.com", StringComparison.OrdinalIgnoreCase);

    /// <summary>Adds <c>temperature</c> (0) and the output limit to <paramref name="body"/> as this server and model take them.</summary>
    public static void Apply(JsonObject body, string baseUrl, string model, int? maxTokens)
    {
        var c = Current(baseUrl, model);
        if (c.Temperature) body["temperature"] = 0;
        if (maxTokens is { } n) body[c.MaxCompletionTokens ? "max_completion_tokens" : "max_tokens"] = n;
    }

    /// <summary>
    /// Reads a 400 answer. True when it names <c>temperature</c>, <c>max_tokens</c> or
    /// <c>max_completion_tokens</c> and a different choice is left to try: the next
    /// <see cref="Apply"/> for this server and model uses it.
    /// </summary>
    public static bool Learn(string baseUrl, string model, string errorBody)
    {
        string? param;
        try
        {
            using var doc = JsonDocument.Parse(errorBody);
            param = doc.RootElement.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.Object
                && e.TryGetProperty("param", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
        }
        catch (JsonException) { return false; }

        var now = Current(baseUrl, model);
        var next = param switch
        {
            "temperature" when now.Temperature => now with { Temperature = false },
            "max_tokens" when !now.MaxCompletionTokens => now with { MaxCompletionTokens = true },
            "max_completion_tokens" when now.MaxCompletionTokens => now with { MaxCompletionTokens = false },
            _ => null,
        };
        if (next is null) return false;
        Learned[Key(baseUrl, model)] = next;
        return true;
    }
}
