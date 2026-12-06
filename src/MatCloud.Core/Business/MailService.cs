using System.Globalization;
using System.Text.RegularExpressions;
using MatCloud.Contract.Mail;
using MatCloud.Core.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using MimeKit;

namespace MatCloud.Core.Business;

/// <summary>The answer of a send: the mail, or the HTTP status and the German message (at a field for 400).</summary>
public sealed record MailResult(MailSent? Sent, int Status, string? Error = null, string? Field = null)
{
    public bool Ok => Sent is not null;

    public static MailResult Fail(int status, string error, string? field = null) => new(null, status, error, field);
}

/// <summary>The own mail settings of the administration (used while MatSMTP is not bound). The password is never handed out, only whether one is set.</summary>
public sealed record MailSettings(string? Host, int Port, MailSecurity Security, string? UserName, bool HasPassword, string? SenderAddress, int DailyLimit);

/// <summary>What the administration saves: an empty <see cref="Password"/> keeps the one set before, <see cref="ClearPassword"/> removes it.</summary>
public sealed record MailSettingsInput(string? Host, int? Port, MailSecurity Security, string? UserName, string? Password, bool ClearPassword, string? SenderAddress, int? DailyLimit);

/// <summary>A line of "Gesendete Mails".</summary>
public sealed record SentMailRow(long Id, DateTime SentDate, string App, string DeviceName, string Recipients, string Subject, int Attachments, long Size, bool Delivered, string? Error);

/// <summary>
/// Mail through MatCloud (MatCloud.Contract.Mail, docs/CONTRACT.md "Mail"): a service of the platform for every app. A device sends in the name of its
/// account; the cloud sends through MatSMTP when a broker bound it, else through the own settings of the administration, else not at all (503). Every
/// mail is recorded for its account (never its text) and counts against the account's daily limit; the records go after <see cref="KeepDays"/> days.
/// </summary>
public static class MailService
{
    public const int KeepDays = 90;

    public const int DefaultDailyLimit = 200;

    public const int MaxDailyLimit = 10_000;

    private const string HostKey = "Mail.Host";
    private const string PortKey = "Mail.Port";
    private const string SecurityKey = "Mail.Security";
    private const string UserNameKey = "Mail.UserName";
    private const string PasswordKey = "Mail.Password";
    private const string SenderKey = "Mail.Sender";
    private const string DailyLimitKey = "Mail.DailyLimit";

    private static readonly Regex ContentType = new("^[a-zA-Z0-9][a-zA-Z0-9!#$&^_.+-]{0,63}/[a-zA-Z0-9][a-zA-Z0-9!#$&^_.+-]{0,126}$", RegexOptions.CultureInvariant);

    // ---- the devices ----

    /// <summary>Whether this cloud sends mail and the limits, with the mails of the account in the last 24 hours.</summary>
    public static async Task<MailStatus> StatusAsync(AppDbContext db, Actor actor, MailSetup setup, CancellationToken ct = default)
    {
        var server = await ServerAsync(db, setup, ct);
        return new MailStatus(server is not null, server?.SenderAddress, MailContract.MaxRecipients, MailContract.MaxMessageBytes,
            await DailyLimitAsync(db, ct), await SentTodayAsync(db, actor.UserId, ct));
    }

    /// <summary>Sends a mail of a device (or of the account in the browser) and records it.</summary>
    public static async Task<MailResult> SendAsync(AppDbContext db, Actor actor, MailSetup setup, MailMessage? message, CancellationToken ct = default)
    {
        if (Validate(message) is { } problem)
        {
            return problem;
        }

        var size = SizeOf(message!);
        if (size > MailContract.MaxMessageBytes)
        {
            return MailResult.Fail(413, $"Die Mail ist zu groß: höchstens {MailContract.MaxMessageBytes / (1024 * 1024)} MB mit allen Anhängen.");
        }

        var server = await ServerAsync(db, setup, ct);
        if (server is null)
        {
            return MailResult.Fail(503, "Diese MatCloud versendet keine Mails. Ein Administrator richtet das unter Administration › Mail ein.");
        }

        var limit = await DailyLimitAsync(db, ct);
        if (await SentTodayAsync(db, actor.UserId, ct) >= limit)
        {
            return MailResult.Fail(429, $"Das Tageslimit von {limit} Mails für dieses Konto ist erreicht. In 24 Stunden geht es weiter.");
        }

        var user = await db.Users.AsNoTracking().FirstAsync(u => u.Id == actor.UserId, ct);
        var mime = Compose(message!, server, message!.SenderName ?? user.DisplayName, actor.App);
        var record = new SentMail
        {
            UserId = actor.UserId,
            App = actor.App ?? "web",
            DeviceId = actor.DeviceId,
            DeviceName = Cut(actor.Source, 100),
            Recipients = Cut(string.Join(", ", AllRecipients(message!)), 4000),
            Subject = Cut(message!.Subject.Trim(), MailContract.MaxSubjectLength),
            Attachments = message.Attachments?.Count ?? 0,
            Size = size,
            SentDate = DateTime.UtcNow,
        };

        string? error = null;
        try
        {
            await setup.Transport.SendAsync(server, mime, ct);
            record.Delivered = true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // the mail server's own words (a refused recipient, a wrong password), without the stack
            error = Cut(ex.Message.ReplaceLineEndings(" ").Trim(), 500);
            record.Error = error;
        }

        db.SentMails.Add(record);
        await db.SaveChangesAsync(ct);
        if (error is not null)
        {
            return MailResult.Fail(502, "Der Mailserver hat die Mail nicht angenommen: " + error);
        }

        return new MailResult(new MailSent(record.Id, new DateTimeOffset(record.SentDate, TimeSpan.Zero)), 200);
    }

    /// <summary>What is wrong with a mail before anything is sent (400 at the field of the contract), or null.</summary>
    public static MailResult? Validate(MailMessage? message)
    {
        if (message is null)
        {
            return MailResult.Fail(400, "Die Mail fehlt.");
        }

        if (message.To is null || message.To.Count == 0)
        {
            return MailResult.Fail(400, "Mindestens ein Empfänger.", "to");
        }

        foreach (var (list, field) in new[] { (message.To, "to"), (message.Cc, "cc"), (message.Bcc, "bcc") })
        {
            for (var i = 0; i < (list?.Count ?? 0); i++)
            {
                if (!IsAddress(list![i]))
                {
                    return MailResult.Fail(400, $"Keine gültige Adresse: {Cut(list[i] ?? string.Empty, 80)}", $"{field}[{i}]");
                }
            }
        }

        if (AllRecipients(message).Count() > MailContract.MaxRecipients)
        {
            return MailResult.Fail(400, $"Höchstens {MailContract.MaxRecipients} Empfänger.", "to");
        }

        if (string.IsNullOrWhiteSpace(message.Subject) || message.Subject.Length > MailContract.MaxSubjectLength || HasControl(message.Subject))
        {
            return MailResult.Fail(400, $"Ein Betreff mit 1 bis {MailContract.MaxSubjectLength} Zeichen in einer Zeile.", "subject");
        }

        if (message.Text is null)
        {
            return MailResult.Fail(400, "Der Text fehlt.", "text");
        }

        if (message.SenderName is { } name && (name.Length > MailContract.MaxSenderNameLength || HasControl(name)))
        {
            return MailResult.Fail(400, $"Ein Absendername mit höchstens {MailContract.MaxSenderNameLength} Zeichen in einer Zeile.", "senderName");
        }

        if (message.ReplyTo is { } replyTo && !IsAddress(replyTo))
        {
            return MailResult.Fail(400, "Keine gültige Antwortadresse.", "replyTo");
        }

        var attachments = message.Attachments ?? [];
        if (attachments.Count > MailContract.MaxAttachments)
        {
            return MailResult.Fail(400, $"Höchstens {MailContract.MaxAttachments} Anhänge.", "attachments");
        }

        for (var i = 0; i < attachments.Count; i++)
        {
            var a = attachments[i];
            if (a is null || string.IsNullOrWhiteSpace(a.FileName) || a.FileName.Length > 200 || HasControl(a.FileName)
                || a.FileName.IndexOfAny(['/', '\\']) >= 0)
            {
                return MailResult.Fail(400, "Ein Anhang braucht einen Dateinamen ohne Pfad (höchstens 200 Zeichen).", $"attachments[{i}].fileName");
            }

            if (string.IsNullOrEmpty(a.ContentType) || !ContentType.IsMatch(a.ContentType))
            {
                return MailResult.Fail(400, "Ein Anhang braucht einen Typ wie application/pdf.", $"attachments[{i}].contentType");
            }

            if (a.Content is null)
            {
                return MailResult.Fail(400, "Der Inhalt des Anhangs fehlt.", $"attachments[{i}].content");
            }
        }

        return null;
    }

    /// <summary>The size of a mail as the limit counts it: the texts (UTF-8) and the attachments (decoded).</summary>
    public static long SizeOf(MailMessage message)
        => System.Text.Encoding.UTF8.GetByteCount(message.Text ?? string.Empty) + System.Text.Encoding.UTF8.GetByteCount(message.Html ?? string.Empty)
           + (message.Attachments ?? []).Sum(a => (long)(a?.Content?.Length ?? 0));

    /// <summary>The mail as it goes out: from the cloud's sender address with the given name, answers to <see cref="MailMessage.ReplyTo"/>.</summary>
    public static MimeMessage Compose(MailMessage message, MailServer server, string senderName, string? app)
    {
        var mime = new MimeMessage();
        mime.From.Add(new MailboxAddress(senderName.Trim(), server.SenderAddress));
        if (!string.IsNullOrWhiteSpace(message.ReplyTo))
        {
            mime.ReplyTo.Add(MailboxAddress.Parse(message.ReplyTo.Trim()));
        }

        mime.To.AddRange(message.To.Select(a => MailboxAddress.Parse(a.Trim())));
        mime.Cc.AddRange((message.Cc ?? []).Select(a => MailboxAddress.Parse(a.Trim())));
        mime.Bcc.AddRange((message.Bcc ?? []).Select(a => MailboxAddress.Parse(a.Trim())));
        mime.Subject = message.Subject.Trim();
        if (app is not null)
        {
            mime.Headers.Add("X-MatCloud-App", app);
        }

        var body = new BodyBuilder { TextBody = message.Text, HtmlBody = string.IsNullOrEmpty(message.Html) ? null : message.Html };
        foreach (var a in message.Attachments ?? [])
        {
            body.Attachments.Add(a.FileName.Trim(), a.Content, MimeKit.ContentType.Parse(a.ContentType));
        }

        mime.Body = body.ToMessageBody();
        return mime;
    }

    // ---- the account ----

    /// <summary>
    /// The mails the account sent (newest first), at most <paramref name="take"/>, narrowed by a text in the recipients or the subject and by an app;
    /// with the number of all its records.
    /// </summary>
    public static async Task<(IReadOnlyList<SentMailRow> Items, int Total)> SentAsync(AppDbContext db, Actor actor, string? search = null, string? app = null,
        int take = 200, CancellationToken ct = default)
    {
        var mine = db.SentMails.AsNoTracking().Where(m => m.UserId == actor.UserId);
        var total = await mine.CountAsync(ct);
        var query = mine;
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = "%" + search.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            query = query.Where(m => EF.Functions.ILike(m.Recipients, pattern) || EF.Functions.ILike(m.Subject, pattern));
        }

        if (!string.IsNullOrEmpty(app))
        {
            query = query.Where(m => m.App == app);
        }

        var items = await query.OrderByDescending(m => m.SentDate).ThenByDescending(m => m.Id).Take(take)
            .Select(m => new SentMailRow(m.Id, m.SentDate, m.App, m.DeviceName, m.Recipients, m.Subject, m.Attachments, m.Size, m.Delivered, m.Error))
            .ToListAsync(ct);
        return (items, total);
    }

    // ---- the administration ----

    /// <summary>The mail server in force: MatSMTP when it is bound, else the own settings when a server and a sender are set, else null (no mail).</summary>
    public static async Task<MailServer?> ServerAsync(AppDbContext db, MailSetup setup, CancellationToken ct = default)
    {
        var smtp = setup.Smtp;
        var values = await ValuesAsync(db, ct);
        if (smtp.IsConfigured)
        {
            var sender = smtp.FromAddress ?? Value(values, SenderKey);
            if (sender is null)
            {
                return null;
            }

            var security = smtp.UseTls ? MailSecurity.Tls : smtp.UseStartTls ? MailSecurity.StartTls : MailSecurity.None;
            return new MailServer(smtp.Host!, smtp.Port, security, smtp.Username, smtp.Password, sender, Fixed: true);
        }

        var own = Read(values);
        if (own.Host is null || own.SenderAddress is null)
        {
            return null;
        }

        var password = Value(values, PasswordKey) is { } protectedPassword ? Unprotect(setup, protectedPassword) : null;
        return new MailServer(own.Host, own.Port, own.Security, own.UserName, password, own.SenderAddress, Fixed: false);
    }

    /// <summary>The own settings (administrators only).</summary>
    public static async Task<MailSettings> SettingsAsync(AppDbContext db, Actor actor, CancellationToken ct = default)
    {
        UserService.RequireAdmin(actor);
        return Read(await ValuesAsync(db, ct));
    }

    /// <summary>Saves the own settings (administrators only). An empty server switches the own mail off.</summary>
    public static async Task<Outcome> SaveSettingsAsync(AppDbContext db, Actor actor, MailSetup setup, MailSettingsInput input, CancellationToken ct = default)
    {
        UserService.RequireAdmin(actor);
        var host = Clean(input.Host);
        if (host is not null && (host.Length > 200 || host.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)) || host.Contains("://", StringComparison.Ordinal)))
        {
            return Outcome.Fail("Nur der Name oder die Adresse des Servers, ohne http:// und ohne Leerzeichen.", "Host");
        }

        var port = input.Port ?? DefaultPort(input.Security);
        if (port is < 1 or > 65535)
        {
            return Outcome.Fail("Ein Port von 1 bis 65535.", "Port");
        }

        var sender = Clean(input.SenderAddress);
        if (host is not null && sender is null)
        {
            return Outcome.Fail("Die Absenderadresse fehlt: von ihr gehen die Mails aus.", "SenderAddress");
        }

        if (sender is not null && !IsAddress(sender))
        {
            return Outcome.Fail("Keine gültige Adresse.", "SenderAddress");
        }

        var userName = Clean(input.UserName);
        if (userName is { Length: > 200 })
        {
            return Outcome.Fail("Höchstens 200 Zeichen.", "UserName");
        }

        var limit = input.DailyLimit ?? DefaultDailyLimit;
        if (limit is < 1 or > MaxDailyLimit)
        {
            return Outcome.Fail($"Ein Tageslimit von 1 bis {MaxDailyLimit}.", "DailyLimit");
        }

        await SetAsync(db, HostKey, host, ct);
        await SetAsync(db, PortKey, port.ToString(CultureInfo.InvariantCulture), ct);
        await SetAsync(db, SecurityKey, input.Security.ToString(), ct);
        await SetAsync(db, UserNameKey, userName, ct);
        await SetAsync(db, SenderKey, sender, ct);
        await SetAsync(db, DailyLimitKey, limit.ToString(CultureInfo.InvariantCulture), ct);
        if (input.ClearPassword || userName is null)
        {
            await SetAsync(db, PasswordKey, null, ct);
        }
        else if (!string.IsNullOrEmpty(input.Password))
        {
            if (input.Password.Length > 500)
            {
                return Outcome.Fail("Höchstens 500 Zeichen.", "Password");
            }

            await SetAsync(db, PasswordKey, setup.Protector.Protect(input.Password), ct);
        }

        await db.SaveChangesAsync(ct);
        return Outcome.Success();
    }

    /// <summary>A test mail to <paramref name="to"/> through the server in force (administrators only); not counted against an account.</summary>
    public static async Task<Outcome> SendTestAsync(AppDbContext db, Actor actor, MailSetup setup, string? to, CancellationToken ct = default)
    {
        UserService.RequireAdmin(actor);
        if (!IsAddress(to))
        {
            return Outcome.Fail("Keine gültige Adresse.", "TestAddress");
        }

        var server = await ServerAsync(db, setup, ct);
        if (server is null)
        {
            return Outcome.Fail("Es ist noch kein Mailserver eingerichtet.", "Host");
        }

        var message = new MailMessage
        {
            To = [to!.Trim()],
            Subject = "Testmail der MatCloud",
            Text = "Diese Mail kam von der MatCloud. Wenn sie angekommen ist, können die Apps Mails über die MatCloud senden.",
        };
        try
        {
            await setup.Transport.SendAsync(server, Compose(message, server, "MatCloud", null), ct);
            return Outcome.Success();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Outcome.Fail("Der Mailserver hat die Testmail nicht angenommen: " + Cut(ex.Message.ReplaceLineEndings(" ").Trim(), 300), "TestAddress");
        }
    }

    /// <summary>The mails of all accounts in the last 24 hours and 30 days, refused ones among them (numbers only: an administrator sees no mail of others).</summary>
    public static async Task<(int Today, int Month, int Refused)> CountsAsync(AppDbContext db, Actor actor, CancellationToken ct = default)
    {
        UserService.RequireAdmin(actor);
        var day = DateTime.UtcNow.AddDays(-1);
        var month = DateTime.UtcNow.AddDays(-30);
        var mails = db.SentMails.AsNoTracking();
        return (await mails.CountAsync(m => m.SentDate > day, ct), await mails.CountAsync(m => m.SentDate > month, ct),
            await mails.CountAsync(m => m.SentDate > month && !m.Delivered, ct));
    }

    /// <summary>The housekeeping: records older than <see cref="KeepDays"/> days go.</summary>
    public static Task<int> CleanUpAsync(AppDbContext db, CancellationToken ct = default)
    {
        var before = DateTime.UtcNow.AddDays(-KeepDays);
        return db.SentMails.Where(m => m.SentDate < before).ExecuteDeleteAsync(ct);
    }

    public static int DefaultPort(MailSecurity security) => security switch
    {
        MailSecurity.Tls => 465,
        MailSecurity.StartTls => 587,
        _ => 25,
    };

    // ---- helpers ----

    private static async Task<int> DailyLimitAsync(AppDbContext db, CancellationToken ct)
        => Read(await ValuesAsync(db, ct)).DailyLimit;

    private static Task<int> SentTodayAsync(AppDbContext db, long userId, CancellationToken ct)
    {
        var day = DateTime.UtcNow.AddDays(-1);
        return db.SentMails.AsNoTracking().CountAsync(m => m.UserId == userId && m.SentDate > day, ct);
    }

    private static async Task<Dictionary<string, string>> ValuesAsync(AppDbContext db, CancellationToken ct)
        => await db.SystemSettings.AsNoTracking().Where(s => s.Key.StartsWith("Mail.")).ToDictionaryAsync(s => s.Key, s => s.Value, ct);

    private static MailSettings Read(Dictionary<string, string> values)
    {
        var security = Enum.TryParse<MailSecurity>(Value(values, SecurityKey), out var s) ? s : MailSecurity.StartTls;
        var port = int.TryParse(Value(values, PortKey), NumberStyles.None, CultureInfo.InvariantCulture, out var p) && p is > 0 and <= 65535 ? p : DefaultPort(security);
        var limit = int.TryParse(Value(values, DailyLimitKey), NumberStyles.None, CultureInfo.InvariantCulture, out var l) && l is > 0 and <= MaxDailyLimit ? l : DefaultDailyLimit;
        return new MailSettings(Value(values, HostKey), port, security, Value(values, UserNameKey), Value(values, PasswordKey) is not null, Value(values, SenderKey), limit);
    }

    private static string? Value(Dictionary<string, string> values, string key)
        => values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;

    private static string? Unprotect(MailSetup setup, string value)
    {
        try
        {
            return setup.Protector.Unprotect(value);
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            // the keys of Data Protection are gone: the server answers "authentication failed", the administrator enters the password again
            return null;
        }
    }

    private static async Task SetAsync(AppDbContext db, string key, string? value, CancellationToken ct)
    {
        var row = await db.SystemSettings.FirstOrDefaultAsync(s => s.Key == key, ct);
        if (value is null)
        {
            if (row is not null)
            {
                db.SystemSettings.Remove(row);
            }

            return;
        }

        if (row is null)
        {
            row = new SystemSetting { Key = key };
            db.SystemSettings.Add(row);
        }

        row.Value = value;
    }

    private static IEnumerable<string> AllRecipients(MailMessage message)
        => message.To.Concat(message.Cc ?? []).Concat(message.Bcc ?? []).Select(a => a.Trim());

    /// <summary>One plain address (<c>name@domain</c>), no display name, no line break, at most 254 characters.</summary>
    public static bool IsAddress(string? value)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length > 254 || HasControl(text) || text.Contains(' ') || text.Count(c => c == '@') != 1)
        {
            return false;
        }

        var at = text.IndexOf('@');
        if (at == 0 || at == text.Length - 1 || !text[(at + 1)..].Contains('.'))
        {
            return false;
        }

        return MailboxAddress.TryParse(text, out var parsed) && string.Equals(parsed.Address, text, StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasControl(string text) => text.Any(char.IsControl);

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string Cut(string text, int length) => text.Length <= length ? text : text[..length];
}
