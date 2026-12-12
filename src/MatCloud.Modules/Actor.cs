namespace MatCloud.Modules;

/// <summary>
/// Who asks the business layer to do something: a person signed in in the browser, or a device of an app (then <see cref="DeviceId"/> and
/// <see cref="App"/> are set: a device reads and writes only the data of its app). Every function of the business layer takes it and decides with it
/// what is allowed. The host makes it (<see cref="ICloudAccounts.Current"/>, <see cref="IDeviceRoutes.ActorOf"/>); for a device it carries the grants
/// of the installed modules to the device's app (<see cref="GuestOf"/>, <see cref="ReadingGuestOf"/>).
/// </summary>
public sealed record Actor(long UserId, bool IsAdmin, long? DeviceId = null, string? DeviceName = null, string? App = null)
{
    /// <summary>The name of what this actor writes: the device, or "Web".</summary>
    public string Source => DeviceName ?? WebSource;

    /// <summary>The source of what the browser writes.</summary>
    public const string WebSource = "Web";

    /// <summary>For a device: the apps whose modules let the device's app use their data (<see cref="ICloudModule.GuestApps"/>). Empty for the browser.</summary>
    public IReadOnlyCollection<string> GuestOf { get; init; } = [];

    /// <summary>For a device: the apps whose modules let the device's app read their data (<see cref="ICloudModule.ReadingGuestApps"/>). Empty for the browser.</summary>
    public IReadOnlyCollection<string> ReadingGuestOf { get; init; } = [];

    /// <summary>
    /// A device of another app than <paramref name="app"/> may not touch its data (the browser of the account may) – unless the module of
    /// <paramref name="app"/> grants it to the device's app (<see cref="GuestOf"/>). Whether the app is switched on is a question of its own
    /// (<see cref="ICloudAppSwitch.IsEnabledAsync"/>).
    /// </summary>
    public bool MayUse(string app) => DeviceId is null || App == app || GuestOf.Contains(app, StringComparer.Ordinal);

    /// <summary>
    /// The browser of the account or a device of exactly <paramref name="app"/> – the grants do not count. For what only the app itself does; a guest
    /// reaches such data only through the general sync.
    /// </summary>
    public bool IsOwnApp(string app) => DeviceId is null || App == app;

    /// <summary>Whether this actor may READ the data of <paramref name="app"/>: everyone who may use it, and the devices of an app the module lets read (<see cref="ReadingGuestOf"/>).</summary>
    public bool MayRead(string app) => MayUse(app) || ReadingGuestOf.Contains(app, StringComparer.Ordinal);
}

/// <summary>The answer of a change in the business layer: what came out of it, or what is wrong (already worded for the person, in German).</summary>
public sealed record Outcome<T>(T? Value, string? Error, string? Field = null, bool NotFound = false)
{
    /// <summary>True when it worked (no error, found).</summary>
    public bool Ok => Error is null && !NotFound;

    /// <summary>It worked, with this value.</summary>
    public static Outcome<T> Success(T value) => new(value, null);

    /// <summary>It did not work: the message for the person (German), at the field of the form it belongs to.</summary>
    public static Outcome<T> Fail(string error, string? field = null) => new(default, error, field);

    /// <summary>The record does not exist or the actor may not see it: both answer the same (404), so nothing can be probed.</summary>
    public static Outcome<T> Missing() => new(default, null, null, true);
}

/// <summary>An outcome without a value.</summary>
public sealed record Outcome(string? Error, string? Field = null, bool NotFound = false)
{
    /// <summary>True when it worked (no error, found).</summary>
    public bool Ok => Error is null && !NotFound;

    /// <summary>It worked.</summary>
    public static Outcome Success() => new((string?)null);

    /// <summary>It did not work: the message for the person (German), at the field of the form it belongs to.</summary>
    public static Outcome Fail(string error, string? field = null) => new(error, field);

    /// <summary>The record does not exist or the actor may not see it (404).</summary>
    public static Outcome Missing() => new(null, null, true);
}

/// <summary>
/// Raised when an actor asks for something it may not do (only an administrator; another app's data; a switched-off app). The host answers it with 403
/// and the message (German) on its device routes; the pages are guarded too, this is the check of the business layer.
/// </summary>
public sealed class NotAllowedException(string message) : Exception(message);
