using BunonBrain.Application.History;
using BunonBrain.Infrastructure.Production;
using System.Text.Json;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Dtos.Ask;
using BunonBrain.Domain.Entities;
using BunonBrain.Infrastructure.Persistence;
using BunonBrain.Infrastructure.Persistence.Configurations;
using Microsoft.EntityFrameworkCore;

namespace BunonBrain.Infrastructure.Services;

/// <summary>
/// Saved Ask BunonBrain chats (<c>ask_conversations</c> / <c>ask_messages</c>).
/// Each query filters by the owner, so another user's chat is "not found".
/// Chats are kept until their owner deletes them; one holds at most
/// <see cref="MaxMessagesPerConversation"/> questions (a full chat continues in a
/// new one). Older chats are reached with search, dates and the paging cursor.
/// </summary>
public sealed class AskHistoryService : IAskHistoryService
{
    public const int MaxMessagesPerConversation = 200;
    public const int MaxListLimit = 100;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly BunonBrainDbContext _db;

    public AskHistoryService(BunonBrainDbContext db) { _db = db; }

    public async Task<(Guid ConversationId, Guid MessageId)> AppendAsync(
        Guid userId, Guid? conversationId, string question, AskAnswerResponse answer, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        AskConversation? conversation = null;
        if (conversationId is { } id)
        {
            conversation = await _db.AskConversations.FirstOrDefaultAsync(c => c.Id == id && c.UserId == userId, ct);
            if (conversation is not null
                && await _db.AskMessages.CountAsync(m => m.ConversationId == id, ct) >= MaxMessagesPerConversation)
                conversation = null;
        }

        if (conversation is null)
        {
            conversation = new AskConversation { UserId = userId, Title = Title(question), CreatedAt = now, UpdatedAt = now };
            _db.AskConversations.Add(conversation);
        }
        else
        {
            conversation.UpdatedAt = now;
        }

        var message = new AskMessage
        {
            ConversationId = conversation.Id,
            Question = question.Trim(),
            Answer = answer.Finding,
            Mode = answer.Mode,
            Confidence = answer.Confidence,
            CitationsJson = JsonSerializer.Serialize(answer.Citations, Json),
            Cached = answer.Cached,
            CachedQuestion = answer.Cached ? answer.CachedQuestion : null,
            CreatedAt = now,
        };
        _db.AskMessages.Add(message);
        await _db.SaveChangesAsync(ct);

        return (conversation.Id, message.Id);
    }

    public async Task<IReadOnlyList<AskConversationSummary>> ListAsync(Guid userId, AskHistoryQuery query, CancellationToken ct)
    {
        var chats = _db.AskConversations.AsNoTracking().Where(c => c.UserId == userId);
        if (!string.IsNullOrWhiteSpace(query.Q))
        {
            var pattern = "%" + ProductionSupport.EscapeLike(query.Q.Trim()) + "%";
            chats = chats.Where(c => EF.Functions.ILike(c.Title, pattern, "\\")
                || c.Messages.Any(m => EF.Functions.ILike(m.Question, pattern, "\\") || EF.Functions.ILike(m.Answer, pattern, "\\")));
        }
        // A chat belongs to every day something was asked in it.
        var days = HistoryWindow.Of(query.From, query.To);
        if (days.From is not null || days.Before is not null)
        {
            var (since, until) = (days.From ?? DateTimeOffset.MinValue, days.Before ?? DateTimeOffset.MaxValue);
            chats = chats.Where(c => c.Messages.Any(m => m.CreatedAt >= since && m.CreatedAt < until));
        }
        if (query.Before is { } cursor)
        {
            var last = await _db.AskConversations.AsNoTracking().Where(c => c.Id == cursor && c.UserId == userId)
                .Select(c => (DateTimeOffset?)c.UpdatedAt).FirstOrDefaultAsync(ct);
            if (last is not { } at) return Array.Empty<AskConversationSummary>();
            chats = chats.Where(c => c.UpdatedAt < at || (c.UpdatedAt == at && c.Id.CompareTo(cursor) < 0));
        }
        return await chats
            .OrderByDescending(c => c.UpdatedAt).ThenByDescending(c => c.Id)
            .Take(Math.Clamp(query.Limit, 1, MaxListLimit))
            .Select(c => new AskConversationSummary(
                c.Id, c.Title, c.CreatedAt, c.UpdatedAt,
                c.Messages.Count,
                c.Messages.OrderByDescending(m => m.CreatedAt).Select(m => m.Question).FirstOrDefault()))
            .ToListAsync(ct);
    }

    public async Task<AskConversationDetail?> GetAsync(Guid userId, Guid conversationId, CancellationToken ct)
    {
        var c = await _db.AskConversations.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == conversationId && x.UserId == userId, ct);
        if (c is null) return null;
        var messages = await _db.AskMessages.AsNoTracking()
            .Where(m => m.ConversationId == conversationId)
            .OrderBy(m => m.CreatedAt)
            .ToListAsync(ct);
        return new AskConversationDetail(c.Id, c.Title, c.CreatedAt, c.UpdatedAt, messages.Select(ToDto).ToList());
    }

    public async Task<bool> DeleteAsync(Guid userId, Guid conversationId, CancellationToken ct) =>
        await _db.AskConversations.Where(c => c.Id == conversationId && c.UserId == userId).ExecuteDeleteAsync(ct) > 0;

    /// <summary>The first question as a one-line title, cut at a word boundary.</summary>
    internal static string Title(string question)
    {
        var oneLine = string.Join(' ', question.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var max = AskConversationConfiguration.TitleMax;
        if (oneLine.Length <= max) return oneLine.Length == 0 ? "Question" : oneLine;
        var cut = oneLine.LastIndexOf(' ', max - 1);
        return (cut > max / 2 ? oneLine[..cut] : oneLine[..(max - 1)]) + "…";
    }

    internal static AskMessageDto ToDto(AskMessage m) => new(
        m.Id, m.Question, m.Answer, m.Mode, m.Confidence, Citations(m.CitationsJson), m.Cached, m.CachedQuestion, m.CreatedAt);

    private static IReadOnlyList<CitationDto> Citations(string json)
    {
        try { return JsonSerializer.Deserialize<List<CitationDto>>(json, Json) ?? new List<CitationDto>(); }
        catch (JsonException) { return Array.Empty<CitationDto>(); }
    }
}
