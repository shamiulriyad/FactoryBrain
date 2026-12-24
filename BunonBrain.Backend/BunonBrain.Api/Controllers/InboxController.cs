using BunonBrain.Api.Authorization;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Access;
using BunonBrain.Application.Dtos.Access;
using BunonBrain.Api.Middleware;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace BunonBrain.Api.Controllers;

/// <summary>
/// The factory email inbox: mailboxes read over IMAP (read-only; nothing is
/// ever sent) and the messages read from them. Turning an attachment into a
/// document uses the caller's own document rights. See DOCUMENTS.md.
/// </summary>
[ApiController]
[Route("api/inbox")]
public class InboxController : ControllerBase
{
    private readonly IInboxService _svc;
    public InboxController(IInboxService svc) { _svc = svc; }

    private string Trace => HttpContext.TraceIdentifier;
    private IActionResult BadId() => AccessResults.Problem(this, StatusCodes.Status404NotFound, "Not found", "not_found", "No such record.");

    // ── Mailboxes ───────────────────────────────────────────────────────────

    [HttpGet("mailboxes")]
    [RequirePermission(Permissions.InboxManage)]
    public async Task<IActionResult> Mailboxes([FromQuery] Guid? factoryId, CancellationToken ct) =>
        AccessResults.From(this, await _svc.MailboxesAsync(this.Caller(), factoryId, ct));

    [HttpPost("mailboxes")]
    [RequirePermission(Permissions.InboxManage)]
    public async Task<IActionResult> CreateMailbox([FromBody] MailboxWrite body, CancellationToken ct) =>
        AccessResults.From(this, await _svc.CreateMailboxAsync(this.Caller(), body, Trace, ct), m => $"/api/inbox/mailboxes/{m.Id}");

    [HttpPut("mailboxes/{id}")]
    [RequirePermission(Permissions.InboxManage)]
    public async Task<IActionResult> UpdateMailbox([FromRoute] string id, [FromBody] MailboxWrite body, CancellationToken ct) =>
        Guid.TryParse(id, out var g) ? AccessResults.From(this, await _svc.UpdateMailboxAsync(this.Caller(), g, body, Trace, ct)) : BadId();

    /// <summary>Connects and opens the folder: <c>{ ok, error }</c>.</summary>
    [HttpPost("mailboxes/{id}/test")]
    [RequirePermission(Permissions.InboxManage)]
    public async Task<IActionResult> TestMailbox([FromRoute] string id, CancellationToken ct)
    {
        if (!Guid.TryParse(id, out var g)) return BadId();
        var r = await _svc.TestMailboxAsync(this.Caller(), g, ct);
        return r.Outcome == AccessOutcome.Ok ? Ok(new { ok = r.Value is null, error = r.Value }) : AccessResults.From(this, r);
    }

    [HttpPost("mailboxes/{id}/sync")]
    [RequirePermission(Permissions.InboxManage)]
    public async Task<IActionResult> SyncMailbox([FromRoute] string id, CancellationToken ct) =>
        Guid.TryParse(id, out var g) ? AccessResults.From(this, await _svc.SyncMailboxAsync(this.Caller(), g, ct)) : BadId();

    // ── Messages ────────────────────────────────────────────────────────────

    [HttpGet("messages")]
    [RequirePermission(Permissions.InboxView)]
    public async Task<IActionResult> Messages([FromQuery] Guid? factoryId, [FromQuery] string? status, [FromQuery] string? category, [FromQuery] string? q,
        [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken ct) =>
        AccessResults.From(this, await _svc.MessagesAsync(this.Caller(), new InboxQuery(factoryId, status, category, q, page ?? 1, pageSize ?? 25, from, to), ct));

    [HttpGet("messages/{id}")]
    [RequirePermission(Permissions.InboxView)]
    public async Task<IActionResult> Message([FromRoute] string id, CancellationToken ct) =>
        Guid.TryParse(id, out var g) ? AccessResults.From(this, await _svc.MessageAsync(this.Caller(), g, ct)) : BadId();

    [HttpGet("attachments/{id}")]
    [RequirePermission(Permissions.InboxView)]
    public async Task<IActionResult> Attachment([FromRoute] string id, CancellationToken ct)
    {
        if (!Guid.TryParse(id, out var g)) return BadId();
        var r = await _svc.AttachmentAsync(this.Caller(), g, ct);
        if (r.Outcome != AccessOutcome.Ok) return AccessResults.From(this, r);
        // Served only with the validated type, never sniffed, never cached, and sandboxed when shown inline.
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Content-Security-Policy"] = "default-src 'none'; img-src 'self' data:; style-src 'unsafe-inline'; sandbox";
        Response.Headers["Cache-Control"] = "private, no-store";
        var inline = r.Value!.ContentType is "application/pdf" || r.Value.ContentType.StartsWith("image/", StringComparison.Ordinal);
        Response.Headers["Content-Disposition"] = new System.Net.Mime.ContentDisposition { FileName = r.Value.FileName, Inline = inline }.ToString();
        return File(r.Value.Content, r.Value.ContentType);
    }

    /// <summary>A draft document from an attachment (or an empty form of the type); the caller's document rights apply.</summary>
    [HttpPost("messages/{id}/documents")]
    [RequirePermission(Permissions.InboxView)]
    public async Task<IActionResult> CreateDocument([FromRoute] string id, [FromBody] InboxDocumentRequest body, CancellationToken ct) =>
        Guid.TryParse(id, out var g) ? AccessResults.From(this, await _svc.CreateDocumentAsync(this.Caller(), g, body, Trace, ct)) : BadId();

    [HttpPost("messages/{id}/dismiss")]
    [RequirePermission(Permissions.InboxView)]
    public async Task<IActionResult> Dismiss([FromRoute] string id, CancellationToken ct) =>
        Guid.TryParse(id, out var g) ? AccessResults.From(this, await _svc.SetStatusAsync(this.Caller(), g, "DISMISSED", Trace, ct)) : BadId();

    /// <summary>An AI draft of a reply, for the person to edit and send from their own mail; BunonBrain never sends mail.</summary>
    [HttpPost("messages/{id}/reply-draft")]
    [RequirePermission(Permissions.InboxView)]
    [EnableRateLimiting(RateLimitPolicies.QcUpload)]
    public async Task<IActionResult> ReplyDraft([FromRoute] string id, [FromBody] InboxReplyRequest? body, CancellationToken ct) =>
        Guid.TryParse(id, out var g) ? AccessResults.From(this, await _svc.DraftReplyAsync(this.Caller(), g, body ?? new InboxReplyRequest(null, null), Trace, ct)) : BadId();

    [HttpPost("messages/{id}/reopen")]
    [RequirePermission(Permissions.InboxView)]
    public async Task<IActionResult> Reopen([FromRoute] string id, CancellationToken ct) =>
        Guid.TryParse(id, out var g) ? AccessResults.From(this, await _svc.SetStatusAsync(this.Caller(), g, "NEW", Trace, ct)) : BadId();
}
