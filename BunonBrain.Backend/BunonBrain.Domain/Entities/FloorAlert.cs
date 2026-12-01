using BunonBrain.Domain.Enums;

namespace BunonBrain.Domain.Entities;

/// <summary>
/// Floor alert pushed to a supervisor (simulated WhatsApp channel in the
/// demo). Mirrors <c>src/data/floorAlerts.ts</c>.
/// </summary>
public class FloorAlert
{
    public string Id { get; set; } = default!;            // "alert-1"
    /// <summary>The factory this row is about; null = platform-level (only a platform administrator sees it).</summary>
    public Guid? FactoryId { get; set; }
    public string Channel { get; set; } = "whatsapp_sim";
    public string? ApprovalId { get; set; }
    public string? InsightId { get; set; }
    public string BodyEn { get; set; } = default!;
    public string BodyBn { get; set; } = default!;
    public FloorAlertSeverity Severity { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public bool Read { get; set; }
}
