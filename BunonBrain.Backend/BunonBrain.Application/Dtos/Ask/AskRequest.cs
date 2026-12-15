namespace BunonBrain.Application.Dtos.Ask;

/// <summary>POST /api/ask body.</summary>
public record AskRequest(
    string Query,
    string? AgentId,
    RagFilter? Filter,
    /// <summary>Saved chat to add this question to; null starts a new chat.</summary>
    Guid? ConversationId = null,
    /// <summary>True: don't reuse an earlier answer, ask the model again.</summary>
    bool? Fresh = null,
    /// <summary>
    /// The company whose documents to search (with the shared library).
    /// Optional for someone with one company; a platform administrator who
    /// leaves it out searches the shared library only.
    /// </summary>
    Guid? FactoryId = null
);

public record RagFilter(
    RagDepartment? Department,
    RagCategory? Category
);

public enum RagDepartment { Sewing, Cutting, Finishing, Qc, General }
public enum RagCategory { Manuals, Compliance, Qc, Policy, Sop }
