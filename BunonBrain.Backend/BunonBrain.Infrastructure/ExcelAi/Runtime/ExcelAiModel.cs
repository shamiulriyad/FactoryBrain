using System.Reflection;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Access;
using BunonBrain.Application.ExcelAi;
using BunonBrain.Application.ExcelAi.Runtime;
using BunonBrain.Infrastructure.Documents;

namespace BunonBrain.Infrastructure.ExcelAi.Runtime;

/// <summary>
/// The assistant's language model: the repo's <see cref="DocumentAiClient"/> (provider and key from
/// Settings → AI, retries, ai_api_usage logging), temperature 0, purpose <c>excel_ai</c>, entity = the run.
/// </summary>
public sealed class DocumentAiExcelModel : IExcelAiModel
{
    public const string Purpose = "excel_ai";
    public const string EntityRun = "excel_ai_run";
    private readonly DocumentAiClient _ai;
    public DocumentAiExcelModel(DocumentAiClient ai) { _ai = ai; }

    public DocAiStatus Status() => _ai.Status();

    public async Task<ExcelAiModelReply> CompleteAsync(string system, string user, int maxTokens, Guid factoryId, Guid runId, Guid userId, CancellationToken ct)
    {
        var r = await _ai.CallAsync(Purpose, system, user, null, maxTokens, new AiCallContext(factoryId, EntityRun, runId.ToString(), userId), ct);
        return new ExcelAiModelReply(r.Json, r.Provider, r.Model);
    }
}

/// <summary>The stored system prompt (Appendix A, versioned as <see cref="ExcelAiOptions.PromptVersion"/>) plus the tool protocol.</summary>
public static class ExcelAiPrompt
{
    private static readonly Lazy<string> Template = new(() =>
    {
        var name = $"BunonBrain.ExcelAi.Prompts.{ExcelAiOptions.PromptVersion}.txt";
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"The Excel AI system prompt {name} is not embedded.");
        using var reader = new StreamReader(s);
        return reader.ReadToEnd();
    });

    /// <summary>The prompt as stored, before any value is filled in (for tests and the docs).</summary>
    public static string Raw => Template.Value;

    public static string Render(string companyName, string role, DateOnly today, string timeZone) =>
        Template.Value
            .Replace("{company_name}", companyName, StringComparison.Ordinal)
            .Replace("{role}", role, StringComparison.Ordinal)
            .Replace("{date}", today.ToString("dddd d MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{time_zone}", timeZone, StringComparison.Ordinal)
        + "\n" + AgentTools.Protocol(AccessCatalog.AllRoles.Select(r => r.Id));
}
