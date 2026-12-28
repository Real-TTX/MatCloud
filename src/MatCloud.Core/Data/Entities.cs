namespace MatCloud.Core.Data;

/// <summary>What every record has: an Id (BIGINT) and who created and changed it, and when (the columns are filled by <see cref="AppDbContext"/>).</summary>
public abstract class Entity
{
    public long Id { get; set; }

    public DateTime CreateDate { get; set; }

    public long? CreateUserId { get; set; }

    public DateTime UpdateDate { get; set; }

    public long? UpdateUserId { get; set; }
}

/// <summary>A record that supports soft delete: 0 = deleted, 1 = created, 2 = updated.</summary>
public abstract class SoftEntity : Entity
{
    public const short Deleted = 0;
    public const short Created = 1;
    public const short Updated = 2;

    public short UpdateState { get; set; } = Created;
}

/// <summary>An account. Its data in every app is its own: nobody else sees it, an administrator neither.</summary>
public sealed class User : SoftEntity
{
    /// <summary>The name to sign in with (devices and browser); unique, stored in lower case.</summary>
    public string UserName { get; set; } = string.Empty;

    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Empty for an account that only signs in through MatIdentity.</summary>
    public string PasswordHash { get; set; } = string.Empty;

    public bool IsAdmin { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>A password set by an administrator: the person chooses their own at the next sign-in.</summary>
    public bool MustChangePassword { get; set; }

    /// <summary>The person of MatIdentity (the claim <c>sub</c>) this account belongs to; null for a local account.</summary>
    public string? ExternalSubject { get; set; }

    /// <summary>system, light or dark.</summary>
    public string Theme { get; set; } = "system";

    /// <summary>
    /// An account of the registration whose e-mail address is not confirmed yet: it cannot sign in (browser or device) until the link of the mail is
    /// opened. False for every account an administrator, the setup or MatIdentity made.
    /// </summary>
    public bool EmailUnconfirmed { get; set; }

    /// <summary>When the last mail with the link went out (a new one at most every minute).</summary>
    public DateTime? ConfirmMailDate { get; set; }

    public int FailedLogins { get; set; }

    public DateTime? LockoutUntil { get; set; }

    public DateTime? LastLoginDate { get; set; }

    /// <summary>The plan of the account (its space in the cloud); null: the default plan of this MatCloud (<see cref="StoragePlan.IsDefault"/>).</summary>
    public long? StoragePlanId { get; set; }

    public StoragePlan? StoragePlan { get; set; }

    /// <summary>An administrator allowed this account bridges (<see cref="Bridge"/>); administrators may have them anyway.</summary>
    public bool MayBridge { get; set; }
}

/// <summary>
/// A plan: the space an account has in the cloud for everything it keeps (every app and its backups). One plan is the default of every account without
/// one of its own (a new account, the registration, MatIdentity); only an administrator gives an account another one. Seeded: Free (1 GB, the default)
/// and Unbegrenzt.
/// </summary>
public sealed class StoragePlan : Entity
{
    public string Name { get; set; } = string.Empty;

    /// <summary>The space in bytes; null: no limit.</summary>
    public long? QuotaBytes { get; set; }

    /// <summary>The plan of every account without one of its own; exactly one plan is it.</summary>
    public bool IsDefault { get; set; }
}

/// <summary>A signed-in browser. The cookie carries the <see cref="Token"/>; the session lives in the database.</summary>
public sealed class UserSession : Entity
{
    public Guid Token { get; set; } = Guid.NewGuid();

    public long UserId { get; set; }

    public User? User { get; set; }

    public DateTime LastSeenDate { get; set; }

    public DateTime ExpiresDate { get; set; }

    public bool IsRevoked { get; set; }

    public string? UserAgent { get; set; }

    public string? IpAddress { get; set; }

    /// <summary>The ID token of MatIdentity (for its sign-out), only after a sign-in through MatIdentity.</summary>
    public string? IdentityToken { get; set; }

    /// <summary>The claim <c>sid</c> of MatIdentity: a back-channel logout of that session ends this one.</summary>
    public string? IdentitySessionId { get; set; }
}

/// <summary>
/// An app on a computer that signed in (ThixClip on ANNA-PC). It sends its <see cref="Token"/> as a bearer token with every request and reads and
/// writes only the data of its <see cref="App"/>; removing the device (soft delete) ends its access at once.
/// </summary>
public sealed class Device : SoftEntity
{
    public Guid Token { get; set; } = Guid.NewGuid();

    public long UserId { get; set; }

    public User? User { get; set; }

    /// <summary>The app (<c>MatCloud.Contract.CloudApps</c>: clip, note ...).</summary>
    public string App { get; set; } = string.Empty;

    /// <summary>The name the computer gave itself (usually the computer name).</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>windows, macos ...</summary>
    public string Platform { get; set; } = string.Empty;

    public string AppVersion { get; set; } = string.Empty;

    public DateTime LastSeenDate { get; set; }

    public string? IpAddress { get; set; }
}

/// <summary>
/// A sign-in in the browser that a device started: the device shows <see cref="Code"/>, a person confirms it on the page Connect and the device
/// fetches its token with the secret <see cref="Token"/> (once). Ten minutes long; the housekeeping removes old ones.
/// </summary>
public sealed class DeviceLink : Entity
{
    public const short Pending = 0;
    public const short Approved = 1;
    public const short Denied = 2;
    public const short Fetched = 3;

    /// <summary>The secret the device polls with.</summary>
    public Guid Token { get; set; } = Guid.NewGuid();

    /// <summary>The code the person compares: 8 letters and digits without the ones that look alike, stored without the dash (ABCDEFGH).</summary>
    public string Code { get; set; } = string.Empty;

    public string App { get; set; } = string.Empty;

    public string DeviceName { get; set; } = string.Empty;

    public string Platform { get; set; } = string.Empty;

    public string AppVersion { get; set; } = string.Empty;

    public string? IpAddress { get; set; }

    public DateTime ExpiresDate { get; set; }

    public short State { get; set; } = Pending;

    /// <summary>The account that confirmed it.</summary>
    public long? UserId { get; set; }

    /// <summary>The device made when it was confirmed; its token goes to the device with the next poll.</summary>
    public long? DeviceId { get; set; }
}

/// <summary>
/// A bridge (MatDesign docs/BRIDGE.md): the name an app on a server is reachable under, below the bridge domain. Given back it is deleted softly and stays
/// held for its account until <see cref="ReleasedDate"/> is a year ago. The bridge of a removed device stays: another device of the account can take it.
/// </summary>
public sealed class Bridge : SoftEntity
{
    public long UserId { get; set; }

    public User? User { get; set; }

    /// <summary>The app of the device (<c>BridgeContract.Apps</c>).</summary>
    public string App { get; set; } = string.Empty;

    public long? DeviceId { get; set; }

    public Device? Device { get; set; }

    /// <summary>The name in lower case; unique among the live ones.</summary>
    public string Name { get; set; } = string.Empty;

    public DateTime? ReleasedDate { get; set; }

    public DateTime? LastConnectedDate { get; set; }
}

/// <summary>Whether an app is switched on in this installation (no row = on).</summary>
public sealed class AppSetting : Entity
{
    public string App { get; set; } = string.Empty;

    public bool IsEnabled { get; set; } = true;
}

/// <summary>
/// A person's own choice for an app: added on the page Alle Apps (<see cref="IsShown"/>) or hidden. No row: the app shows itself in the switcher and on
/// the overview as soon as it keeps something of theirs. Hiding touches neither the data nor the devices.
/// </summary>
public sealed class AppChoice : Entity
{
    public long UserId { get; set; }

    public User? User { get; set; }

    public string App { get; set; } = string.Empty;

    public bool IsShown { get; set; }
}

/// <summary>A setting of the installation (the public address ...), as text.</summary>
public sealed class SystemSetting : Entity
{
    public string Key { get; set; } = string.Empty;

    public string Value { get; set; } = string.Empty;
}

/// <summary>
/// One item of the general sync (<c>MatCloud.Contract.SyncContract</c>): the data an app without a module of its own keeps, named by
/// <see cref="Collection"/> and <see cref="Key"/>. A deleted item stays as a tombstone (UpdateState 0, its data wiped) so that every device learns of it.
/// </summary>
public sealed class SyncItem : SoftEntity
{
    public long UserId { get; set; }

    public User? User { get; set; }

    public string App { get; set; } = string.Empty;

    public string Collection { get; set; } = string.Empty;

    public string Key { get; set; } = string.Empty;

    /// <summary>The content as the app sent it; null for a tombstone.</summary>
    public string? Data { get; set; }

    public string? ContentHash { get; set; }

    /// <summary>The length of <see cref="Data"/> (characters): the use of an account, without reading the data.</summary>
    public int Size { get; set; }

    /// <summary>The last change on a device: an older change does not overwrite a newer one.</summary>
    public DateTime ClientUpdateDate { get; set; }

    /// <summary>The name of the device that wrote it last.</summary>
    public string? Source { get; set; }

    /// <summary>The number of the last change, from the one sequence <c>SyncRevision</c>.</summary>
    public long Revision { get; set; }
}

/// <summary>
/// A mail an app sent through the cloud (MatCloud.Contract.Mail): the record the account sees under "Gesendete Mails" – who, where to, the subject, the
/// size and the outcome. Never the text or the attachments. Kept for <see cref="Business.MailService.KeepDays"/> days.
/// </summary>
public sealed class SentMail : Entity
{
    public long UserId { get; set; }

    public User? User { get; set; }

    public string App { get; set; } = string.Empty;

    public long? DeviceId { get; set; }

    public string DeviceName { get; set; } = string.Empty;

    /// <summary>The recipients (to, cc and bcc), joined by ", ".</summary>
    public string Recipients { get; set; } = string.Empty;

    public string Subject { get; set; } = string.Empty;

    public int Attachments { get; set; }

    public long Size { get; set; }

    /// <summary>False: the mail server refused it (<see cref="Error"/>); a refused mail counts against the daily limit too.</summary>
    public bool Delivered { get; set; }

    public string? Error { get; set; }

    public DateTime SentDate { get; set; }
}

/// <summary>The state of a mail in the spool.</summary>
public enum SpooledMailState
{
    /// <summary>Waiting for its (next) attempt at <see cref="SpooledMail.NextAttemptDate"/>.</summary>
    Pending = 0,

    /// <summary>The mail server took it.</summary>
    Sent = 1,

    /// <summary>Given up: the server refused it for good, or every attempt failed.</summary>
    Failed = 2,
}

/// <summary>
/// A mail of MatCloud itself (the link of the registration, …) in the spool: written at once, sent by the <c>MailSpoolWorker</c> in the background,
/// tried again with growing pauses while the mail server is away. The message is kept as JSON of <see cref="MatCloud.Contract.Mail.MailMessage"/> (without
/// attachments) until it is sent; then only its record stays (recipients, subject), and that goes after <c>MailSpooler.KeepDays</c>.
/// </summary>
public sealed class SpooledMail : Entity
{
    /// <summary>What it is for, for the administration and the tests ("confirm" = the link of the registration).</summary>
    public string Purpose { get; set; } = string.Empty;

    /// <summary>The account it is about, if any.</summary>
    public long? UserId { get; set; }

    public string Recipients { get; set; } = string.Empty;

    public string Subject { get; set; } = string.Empty;

    /// <summary>The name the mail comes from (the address is the server's sender).</summary>
    public string SenderName { get; set; } = "MatCloud";

    /// <summary>The message as JSON while it waits; empty once it is sent or given up.</summary>
    public string Message { get; set; } = string.Empty;

    public SpooledMailState State { get; set; }

    public int Attempts { get; set; }

    public DateTime NextAttemptDate { get; set; }

    public DateTime? SentDate { get; set; }

    /// <summary>The mail server's words of the last failed attempt.</summary>
    public string? LastError { get; set; }
}

/// <summary>
/// The own mail limits of one account, set by an administrator (Benutzer › Mail). A field that is null takes the limit of Administration › Mail;
/// <see cref="Blocked"/> stops the account sending through the cloud at all. No row = the defaults.
/// </summary>
public sealed class MailLimit : Entity
{
    public long UserId { get; set; }

    public User? User { get; set; }

    public bool Blocked { get; set; }

    /// <summary>Mails in 24 hours; null: the default of the cloud.</summary>
    public int? DailyLimit { get; set; }

    /// <summary>Mails in 30 days; null: the default of the cloud.</summary>
    public int? MonthlyLimit { get; set; }
}
