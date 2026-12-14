namespace BunonBrain.Application.ExcelAi;

/// <summary>Limits of Excel AI for one factory: uploads, retention, the agent's step budget and the token budget.</summary>
public sealed record ExcelAiLimits(
    int MaxFileMb,
    int SupervisorMaxFileMb,
    int MaxSheets,
    int MaxRows,
    int MaxColumns,
    int MaxFilesPerSession,
    int DailyUploadsPerUser,
    int RetentionDays,
    int MaxSteps,
    int MaxToolCalls,
    int DailyTokenBudget)
{
    /// <summary>
    /// The starting values (build prompt section 7 and 8). Targets to ratify
    /// after testing; a factory administrator can change them within <see cref="Caps"/>.
    /// </summary>
    public static readonly ExcelAiLimits Defaults = new(
        MaxFileMb: 10, SupervisorMaxFileMb: 5, MaxSheets: 20, MaxRows: 200_000, MaxColumns: 200, MaxFilesPerSession: 5,
        DailyUploadsPerUser: 50, RetentionDays: 30, MaxSteps: 12, MaxToolCalls: 25, DailyTokenBudget: 2_000_000);

    /// <summary>The highest value a factory may set for each limit (server protection, not policy).</summary>
    public static readonly ExcelAiLimits Caps = new(
        MaxFileMb: 25, SupervisorMaxFileMb: 25, MaxSheets: 50, MaxRows: 500_000, MaxColumns: 500, MaxFilesPerSession: 20,
        DailyUploadsPerUser: 500, RetentionDays: 365, MaxSteps: 20, MaxToolCalls: 50, DailyTokenBudget: 50_000_000);
}

/// <summary>
/// Server configuration of Excel AI. <c>EXCEL_AI_ENABLED</c> switches the
/// whole feature (API and menu): unset means on in Development and Testing
/// and off everywhere else, so it reaches production only when switched on.
/// </summary>
public sealed record ExcelAiOptions(bool Enabled)
{
    /// <summary>Version of the stored system prompt (Appendix A of the build prompt), recorded on every run.</summary>
    public const string PromptVersion = "excel-ai-system.v1";

    public static ExcelAiOptions FromEnvironment(Func<string, string?> read, string environmentName)
    {
        var raw = read("EXCEL_AI_ENABLED")?.Trim();
        bool enabled = raw is { Length: > 0 }
            ? raw.Equals("true", StringComparison.OrdinalIgnoreCase) || raw == "1"
            : environmentName.Equals("Development", StringComparison.OrdinalIgnoreCase) || environmentName.Equals("Testing", StringComparison.OrdinalIgnoreCase);
        return new ExcelAiOptions(enabled);
    }
}
