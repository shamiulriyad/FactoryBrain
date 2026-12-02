using System.Text.RegularExpressions;
using BunonBrain.Application.Abstractions.Interfaces;
using BunonBrain.Application.Documents;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Search;
using MailKit.Security;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MimeKit;

namespace BunonBrain.Infrastructure.Inbox;

/// <summary>Inbox settings from the environment.</summary>
public sealed record InboxOptions(bool PollingEnabled, TimeSpan PollInterval, int MaxPerPoll, int MaxBodyChars)
{
    public const string EnvEnabled = "INBOX_POLLING_ENABLED";
    public const string EnvMinutes = "INBOX_POLL_MINUTES";

    public static InboxOptions FromEnvironment(Func<string, string?> read)
    {
        var enabled = string.Equals(read(EnvEnabled)?.Trim(), "true", StringComparison.OrdinalIgnoreCase);
        var minutes = int.TryParse(read(EnvMinutes), out var m) && m is >= 1 and <= 1440 ? m : 5;
        return new InboxOptions(enabled, TimeSpan.FromMinutes(minutes), 25, 20_000);
    }
}

/// <summary>
/// Reads a mailbox folder over IMAP, read-only (nothing is marked, moved or
/// deleted). The first read of a mailbox takes only the newest messages, so
/// connecting an old mailbox doesn't import years of mail.
/// </summary>
public sealed class ImapMailboxReader : IMailboxReader
{
    private static async Task<ImapClient> ConnectAsync(MailboxConnection c, CancellationToken ct)
    {
        var client = new ImapClient { Timeout = 30_000 };
        try
        {
            await client.ConnectAsync(c.Host, c.Port, c.UseSsl ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTlsWhenAvailable, ct);
            await client.AuthenticateAsync(c.Username, c.Password, ct);
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    public async Task<MailboxFetch> FetchAsync(MailboxConnection c, long? afterUid, int max, CancellationToken ct)
    {
        using var client = await ConnectAsync(c, ct);
        var folder = await client.GetFolderAsync(c.Folder, ct);
        await folder.OpenAsync(FolderAccess.ReadOnly, ct);
        var start = afterUid is { } a ? new UniqueId((uint)Math.Min(uint.MaxValue - 1, a + 1)) : UniqueId.MinValue;
        var found = await folder.SearchAsync(SearchQuery.Uids(new UniqueIdRange(start, UniqueId.MaxValue)), ct);
        var uids = found.Where(u => afterUid is null || u.Id > afterUid).OrderBy(u => u.Id).ToList();
        // First read: the newest messages only. Later reads: the oldest unread first, so none is skipped.
        uids = afterUid is null ? uids.Skip(Math.Max(0, uids.Count - max)).ToList() : uids.Take(max).ToList();
        var list = new List<FetchedMessage>();
        foreach (var uid in uids)
        {
            var msg = await folder.GetMessageAsync(uid, ct);
            var from = msg.From.Mailboxes.FirstOrDefault();
            var attachments = new List<FetchedAttachment>();
            foreach (var part in msg.Attachments.OfType<MimePart>())
            {
                using var ms = new MemoryStream();
                await part.Content.DecodeToAsync(ms, ct);
                attachments.Add(new FetchedAttachment(part.FileName ?? "attachment", part.ContentType.MimeType, ms.ToArray()));
            }
            var body = msg.TextBody ?? (msg.HtmlBody is { } html ? InboxText.FromHtml(html) : null);
            list.Add(new FetchedMessage(uid.Id, msg.MessageId, from?.Address, from?.Name, string.Join(", ", msg.To.Mailboxes.Select(m => m.Address)),
                msg.Subject ?? "", msg.Date == DateTimeOffset.MinValue ? DateTimeOffset.UtcNow : msg.Date, body, attachments));
        }
        await client.DisconnectAsync(true, ct);
        return new MailboxFetch(folder.UidValidity, list);
    }

    public async Task<string?> TestAsync(MailboxConnection c, CancellationToken ct)
    {
        try
        {
            using var client = await ConnectAsync(c, ct);
            var folder = await client.GetFolderAsync(c.Folder, ct);
            await folder.OpenAsync(FolderAccess.ReadOnly, ct);
            await client.DisconnectAsync(true, ct);
            return null;
        }
        catch (AuthenticationException) { return "The mail server refused the username or password (Gmail and Outlook need an app password)."; }
        catch (FolderNotFoundException) { return $"There is no folder '{c.Folder}' in this mailbox."; }
        catch (Exception ex) when (ex is System.Net.Sockets.SocketException or IOException or SslHandshakeException or ImapProtocolException or TimeoutException or OperationCanceledException)
        {
            return $"Could not reach {c.Host}:{c.Port} ({ex.GetType().Name}). Check the host, port and SSL setting.";
        }
    }
}

/// <summary>Plain text from HTML mail, and the document type a message most likely concerns.</summary>
public static class InboxText
{
    public static string FromHtml(string html)
    {
        var noScripts = Regex.Replace(html, "<(script|style)[^>]*>.*?</\\1>", " ", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        var text = Regex.Replace(noScripts, "<[^>]+>", " ");
        return Regex.Replace(System.Net.WebUtility.HtmlDecode(text), "\\s+", " ").Trim();
    }

    /// <summary>
    /// The document type whose keywords the subject, attachment names and body mention most
    /// (deterministic; no AI). The subject and file names count double, and a longer phrase counts more than
    /// a single word, so "proforma invoice" beats "invoice". Null when nothing matches.
    /// </summary>
    public static string? SuggestType(string? subject, IEnumerable<string> fileNames, string? body)
    {
        var head = $"{subject} {string.Join(" ", fileNames)}".ToLowerInvariant();
        var text = (body ?? "").Length > 4000 ? body![..4000].ToLowerInvariant() : (body ?? "").ToLowerInvariant();
        string? best = null; var bestScore = 0;
        foreach (var type in DocumentCatalog.All.Where(t => !t.Generated && t.Keywords is { Count: > 0 }))
        {
            var score = type.Keywords!.Sum(k =>
            {
                var weight = k.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
                return weight * ((head.Contains(k, StringComparison.Ordinal) ? 2 : 0) + (text.Contains(k, StringComparison.Ordinal) ? 1 : 0));
            });
            if (score > bestScore) { best = type.Code; bestScore = score; }
        }
        return best;
    }
}

/// <summary>Reads every active mailbox on an interval (only when <c>INBOX_POLLING_ENABLED=true</c>).</summary>
public sealed class InboxPollingWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly InboxOptions _options;
    private readonly ILogger<InboxPollingWorker> _log;

    public InboxPollingWorker(IServiceScopeFactory scopes, InboxOptions options, ILogger<InboxPollingWorker> log) { _scopes = scopes; _options = options; _log = log; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken); } catch (OperationCanceledException) { return; }
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                List<Guid> ids;
                await using (var scope = _scopes.CreateAsyncScope())
                    ids = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
                        scope.ServiceProvider.GetRequiredService<Persistence.BunonBrainDbContext>().InboxMailboxes.Where(m => m.IsActive).Select(m => m.Id), stoppingToken);
                foreach (var id in ids)
                {
                    await using var scope = _scopes.CreateAsyncScope();
                    var r = await scope.ServiceProvider.GetRequiredService<IInboxService>().PollAsync(id, stoppingToken);
                    if (r.Error is not null) _log.LogWarning("Inbox {MailboxId}: {Error}", id, r.Error);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex) { _log.LogWarning(ex, "Inbox polling failed; retrying in {Interval}.", _options.PollInterval); }
            try { await Task.Delay(_options.PollInterval, stoppingToken); } catch (OperationCanceledException) { return; }
        }
    }
}
