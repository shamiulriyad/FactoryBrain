using BunonBrain.Domain.Enums;

namespace BunonBrain.Application.Dtos.Agents;

/// <summary>
/// One agent as it works for one company. The three agents are shared
/// templates; each company gets its own copy of every one, with its own
/// run counts, readings and history. A platform administrator sees one entry
/// per agent per company; everyone else sees only their own company's.
/// </summary>
public sealed record AgentRosterItem(
    string Id,
    string Name,
    string NameBn,
    string Purpose,
    string PurposeBn,
    RiskTier Risk,
    string Execution,
    string Model,
    IReadOnlyList<string> ContextSlices,
    string Status,
    int TasksToday,
    int RecentCount,
    string? Glyph,
    Guid? FactoryId,
    string? FactoryCode,
    string? FactoryName,
    DateTime? LastRunAt
);

/// <summary>One reading the agent puts in its question: what it is, the value, and where it came from.</summary>
/// <param name="Slice">The agent context slice it belongs to: lines, targets, orders or machines.</param>
public sealed record AgentReading(string Slice, string Label, string Value, string Source);

/// <summary>A factor stored with an earlier run (the readings that run asked about).</summary>
public sealed record AgentRunFactor(string Label, string Value);

/// <summary>An earlier run of the agent for this company: what it found and what happened next.</summary>
public sealed record AgentRunHistoryItem(
    string InsightId,
    string Title,
    string Finding,
    string Stage,
    double Confidence,
    DateTime CreatedAt,
    IReadOnlyList<AgentRunFactor> Factors,
    IReadOnlyList<string> Sources,
    string? ApprovalId,
    string? ApprovalStage
);

/// <summary>State of the RAG service the agent asks.</summary>
public sealed record AgentRagStatus(
    bool Reachable,
    bool Ready,
    string Qdrant,
    string? LlmProvider,
    string? LlmModel,
    string EmbeddingModel,
    string Collection,
    string? Error
);

/// <summary>
/// GET /api/agents/{id}/working: everything about how the agent works for
/// one company, read without running it. <c>Question</c> is exactly what a run
/// now would send to the RAG service.
/// </summary>
public sealed record AgentWorkingView(
    AgentRosterItem Agent,
    string ReadingWindow,
    IReadOnlyList<AgentReading> Readings,
    string Question,
    bool ApprovalRequired,
    string? ApprovalReason,
    string AlertSeverity,
    AgentRagStatus Rag,
    IReadOnlyList<AgentRunHistoryItem> History
);

/// <summary>The run's company could not be decided: the person reaches several (or none), and none was chosen.</summary>
public sealed class AgentFactoryRequiredException : Exception
{
    public AgentFactoryRequiredException()
        : base("Choose the company this agent should work for (factoryId).") { }
}
