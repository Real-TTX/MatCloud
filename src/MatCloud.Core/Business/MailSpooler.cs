using System.Text.Json;
using MailKit.Net.Smtp;
using MatCloud.Contract;
using MatCloud.Contract.Mail;
using MatCloud.Core.Data;
using Microsoft.EntityFrameworkCore;

namespace MatCloud.Core.Business;

/// <summary>A mail of the spool as the administration sees it (no text: the link of a registration is a secret).</summary>
public sealed record SpooledMailRow(long Id, DateTime CreateDate, string Purpose, string Recipients, string Subject, SpooledMailState State, int Attempts,
    DateTime NextAttemptDate, DateTime? SentDate, string? LastError);

/// <summary>The numbers of the spool.</summary>
public sealed record SpoolCounts(int Pending, int Failed, int SentToday);

/// <summary>
/// The mail spool of MatCloud's own mails (the link of the registration, later more): <see cref="EnqueueAsync"/> writes a mail and wakes the worker,
/// <see cref="DeliverDueAsync"/> sends what is due through the mail server in force (Administration › Mail or MatSMTP). A mail that fails waits and is
/// tried again (<see cref="Pauses"/>, about 16 hours in all); a recipient the server refuses for good fails at once. While no mail server is set up, the
/// mails wait without counting an attempt. Several instances on one database never send a mail twice: an attempt first claims its row.
/// The mails of the apps (<see cref="MailService.SendAsync"/>) stay direct: a device learns at once whether its mail went out.
/// </summary>
public static class MailSpooler
{
    /// <summary>How long the records of sent and failed mails stay.</summary>
    public const int KeepDays = 30;

    /// <summary>How long a claimed attempt may take before another instance may try the mail.</summary>
    public static readonly TimeSpan ClaimTime = TimeSpan.FromMinutes(5);

    /// <summary>The pause after the 1st, 2nd, … failed attempt; after the last the mail fails.</summary>
    public static readonly TimeSpan[] Pauses =
    [
        TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(30), TimeSpan.FromHours(1),
        TimeSpan.FromHours(2), TimeSpan.FromHours(4), TimeSpan.FromHours(8),
    ];

    private static readonly SemaphoreSlim Signal = new(0, 1);

    /// <summary>Writes a mail into the spool; it goes out within seconds when a mail server is set up.</summary>
    public static async Task<SpooledMail> EnqueueAsync(AppDbContext db, MailMessage message, string purpose, long? userId = null, string senderName = "MatCloud",
        CancellationToken ct = default)
    {
        var mail = new SpooledMail
        {
            Purpose = Cut(purpose, 32),
            UserId = userId,
            Recipients = Cut(string.Join(", ", message.To.Concat(message.Cc ?? []).Concat(message.Bcc ?? [])), 4000),
            Subject = Cut(message.Subject, 300),
            SenderName = Cut(senderName, 120),
            Message = JsonSerializer.Serialize(message with { Attachments = null }, CloudContract.Json),
            State = SpooledMailState.Pending,
            NextAttemptDate = DateTime.UtcNow,
        };
        db.SpooledMails.Add(mail);
        await db.SaveChangesAsync(ct);
        Wake();
        return mail;
    }

    /// <summary>Wakes the worker (a new mail, a retry of the administration).</summary>
    public static void Wake()
    {
        try
        {
            Signal.Release();
        }
        catch (SemaphoreFullException)
        {
            // already woken
        }
    }

    /// <summary>Waits until <see cref="Wake"/> or the timeout; true when woken.</summary>
    public static Task<bool> WaitAsync(TimeSpan timeout, CancellationToken ct) => Signal.WaitAsync(timeout, ct);

    /// <summary>
    /// Sends the mails that are due (at most <paramref name="max"/>), each after claiming it. Answers how many went out. Without a mail server nothing is
    /// tried and the mails keep waiting.
    /// </summary>
    public static async Task<int> DeliverDueAsync(AppDbContext db, MailSetup setup, int max = 20, CancellationToken ct = default)
    {
        var server = await MailService.ServerAsync(db, setup, ct);
        if (server is null)
        {
            return 0;
        }

        var now = DateTime.UtcNow;
        var due = await db.SpooledMails.AsNoTracking()
            .Where(m => m.State == SpooledMailState.Pending && m.NextAttemptDate <= now)
            .OrderBy(m => m.NextAttemptDate).ThenBy(m => m.Id)
            .Select(m => new { m.Id, m.NextAttemptDate })
            .Take(max)
            .ToListAsync(ct);

        var sent = 0;
        foreach (var candidate in due)
        {
            // claim: only the instance that moves the attempt on from the value it read sends it
            var claimedUntil = DateTime.UtcNow + ClaimTime;
            var claimed = await db.SpooledMails
                .Where(m => m.Id == candidate.Id && m.State == SpooledMailState.Pending && m.NextAttemptDate == candidate.NextAttemptDate)
                .ExecuteUpdateAsync(s => s.SetProperty(m => m.NextAttemptDate, claimedUntil), ct);
            if (claimed == 0)
            {
                continue;
            }

            var mail = await db.SpooledMails.FirstAsync(m => m.Id == candidate.Id, ct);
            if (await TryAsync(setup, server, mail, ct))
            {
                sent++;
            }

            await db.SaveChangesAsync(ct);
        }

        return sent;
    }

    /// <summary>One attempt; sets the state of the mail (not saved).</summary>
    private static async Task<bool> TryAsync(MailSetup setup, MailServer server, SpooledMail mail, CancellationToken ct)
    {
        mail.Attempts++;
        MailMessage? message;
        try
        {
            message = JsonSerializer.Deserialize<MailMessage>(mail.Message, CloudContract.Json);
        }
        catch (JsonException)
        {
            message = null;
        }

        if (message is null || MailService.Validate(message, int.MaxValue) is not null)
        {
            Fail(mail, "Die Mail im Spool ist nicht lesbar.");
            return false;
        }

        try
        {
            await setup.Transport.SendAsync(server, MailService.Compose(message, server, mail.SenderName, null), ct);
            mail.State = SpooledMailState.Sent;
            mail.SentDate = DateTime.UtcNow;
            mail.Message = string.Empty;
            mail.LastError = null;
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var error = Cut(ex.Message.ReplaceLineEndings(" ").Trim(), 500);
            if (IsPermanent(ex) || mail.Attempts > Pauses.Length)
            {
                Fail(mail, error);
            }
            else
            {
                mail.LastError = error;
                mail.NextAttemptDate = DateTime.UtcNow + Pauses[mail.Attempts - 1];
            }

            return false;
        }
    }

    /// <summary>The server refused a recipient or the sender for good (5xx): another attempt would not change it.</summary>
    public static bool IsPermanent(Exception ex)
        => ex is SmtpCommandException { ErrorCode: SmtpErrorCode.RecipientNotAccepted or SmtpErrorCode.SenderNotAccepted or SmtpErrorCode.MessageNotAccepted } command
           && (int)command.StatusCode >= 500;

    private static void Fail(SpooledMail mail, string error)
    {
        mail.State = SpooledMailState.Failed;
        mail.LastError = error;
        mail.Message = string.Empty;
    }

    // ---- the administration ----

    public static async Task<SpoolCounts> CountsAsync(AppDbContext db, Actor actor, CancellationToken ct = default)
    {
        UserService.RequireAdmin(actor);
        var day = DateTime.UtcNow.AddDays(-1);
        var all = db.SpooledMails.AsNoTracking();
        return new SpoolCounts(
            await all.CountAsync(m => m.State == SpooledMailState.Pending, ct),
            await all.CountAsync(m => m.State == SpooledMailState.Failed, ct),
            await all.CountAsync(m => m.State == SpooledMailState.Sent && m.SentDate > day, ct));
    }

    /// <summary>The latest mails of the spool, waiting and failed ones first.</summary>
    public static async Task<IReadOnlyList<SpooledMailRow>> ListAsync(AppDbContext db, Actor actor, int take = 50, CancellationToken ct = default)
    {
        UserService.RequireAdmin(actor);
        return await db.SpooledMails.AsNoTracking()
            .OrderBy(m => m.State == SpooledMailState.Sent).ThenByDescending(m => m.Id)
            .Take(take)
            .Select(m => new SpooledMailRow(m.Id, m.CreateDate, m.Purpose, m.Recipients, m.Subject, m.State, m.Attempts, m.NextAttemptDate, m.SentDate, m.LastError))
            .ToListAsync(ct);
    }

    /// <summary>Tries every waiting mail now (the pauses end).</summary>
    public static async Task<int> RetryNowAsync(AppDbContext db, Actor actor, CancellationToken ct = default)
    {
        UserService.RequireAdmin(actor);
        var now = DateTime.UtcNow;
        var count = await db.SpooledMails.Where(m => m.State == SpooledMailState.Pending && m.NextAttemptDate > now)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.NextAttemptDate, now), ct);
        Wake();
        return count;
    }

    /// <summary>Removes the records of the failed mails.</summary>
    public static async Task<int> ClearFailedAsync(AppDbContext db, Actor actor, CancellationToken ct = default)
    {
        UserService.RequireAdmin(actor);
        return await db.SpooledMails.Where(m => m.State == SpooledMailState.Failed).ExecuteDeleteAsync(ct);
    }

    /// <summary>The housekeeping: the records of sent and failed mails older than <see cref="KeepDays"/> go.</summary>
    public static Task<int> CleanUpAsync(AppDbContext db, CancellationToken ct = default)
    {
        var before = DateTime.UtcNow.AddDays(-KeepDays);
        return db.SpooledMails.Where(m => m.State != SpooledMailState.Pending && m.UpdateDate < before).ExecuteDeleteAsync(ct);
    }

    private static string Cut(string text, int max) => text.Length <= max ? text : text[..max];
}
