namespace MatCloud.Modules;

// The Drive of an account for the work of another module (since 1.7, MatNote docs/DRIVE.md step 5): folders, files, moving, the trash and the feed of changes, also
// without the person in the browser. ICloudFiles is the other way to a file: one file the person opens, only in their browser. Here a module keeps something of the
// person as files in their own drive (the notes) because the person switched that on. The offering module names the apps it lets in (ICloudModule.DriveApps); the host
// joins the two and asks the switches, the account and its space; no module references another.

/// <summary>An item of the person's own drive: a folder or a file.</summary>
/// <param name="Id">Its id: it stays when the item is renamed, moved or put into the trash.</param>
/// <param name="ParentId">The folder it is in; null at the top of the drive.</param>
/// <param name="IsFolder">A folder (it has no size, no <paramref name="ETag"/> and no <paramref name="Sha256"/>).</param>
/// <param name="Name">Its name, a file's with the extension.</param>
/// <param name="Size">The size of a file in bytes.</param>
/// <param name="ETag">The version of a file a write must name (<see cref="ICloudDrive.WriteAsync"/>).</param>
/// <param name="Sha256">The SHA-256 of the content of a file (hex, lower case).</param>
/// <param name="IsTrashed">It lies in the trash, or in a folder there.</param>
/// <param name="Url">Its page in the browser (a path of the host), or null.</param>
public sealed record CloudDriveItem(long Id, long? ParentId, bool IsFolder, string Name, long Size = 0, string? ETag = null, string? Sha256 = null, bool IsTrashed = false,
    string? Url = null);

/// <summary>One change of the feed: the item as it is now, or null when it is gone (deleted, or in the trash).</summary>
public sealed record CloudDriveChange(long Id, CloudDriveItem? Item);

/// <summary>A page of the feed of changes.</summary>
/// <param name="Cursor">Where the next question goes on.</param>
/// <param name="Changes">Each item once, as it is now. The same change may come twice.</param>
/// <param name="HasMore">There is more right now.</param>
/// <param name="IsReset">The cursor was too old or unknown: start again from the empty one and compare everything.</param>
public sealed record CloudDriveChanges(string Cursor, IReadOnlyList<CloudDriveChange> Changes, bool HasMore, bool IsReset);

/// <summary>Why the Drive did not do what was asked.</summary>
public enum CloudDriveFailure
{
    /// <summary>It did.</summary>
    None = 0,

    /// <summary>The item or the folder is not there (or, for a change, in the trash).</summary>
    NotFound,

    /// <summary>The name is taken in the folder (<see cref="CloudDriveAnswer.Current"/>: the item that has it).</summary>
    NameTaken,

    /// <summary>The file has another version by now (<see cref="CloudDriveAnswer.Current"/>: the file as it is).</summary>
    Changed,

    /// <summary>A name the Drive does not take, a folder into itself, a file that is too large.</summary>
    Refused,

    /// <summary>No room left in the drive or in the space of the account.</summary>
    Full,
}

/// <summary>The answer to a change: the item as it is after it, or why not.</summary>
public sealed record CloudDriveAnswer(CloudDriveItem? Item, CloudDriveFailure Failure = CloudDriveFailure.None, CloudDriveItem? Current = null)
{
    /// <summary>True when it was done.</summary>
    public bool Ok => Failure == CloudDriveFailure.None;

    /// <summary>Done.</summary>
    public static CloudDriveAnswer Success(CloudDriveItem item) => new(item);

    /// <summary>Not done.</summary>
    public static CloudDriveAnswer Fail(CloudDriveFailure failure, CloudDriveItem? current = null) => new(null, failure, current);
}

/// <summary>
/// The own drive of one account for one app (<see cref="ICloudDrives.OpenAsync"/>): never a shared drive, nothing others share with the person. Every version and every
/// entry of the activity names the app. Use it for a short piece of work: it lives in the scope it was opened in, one call at a time.
/// </summary>
public interface ICloudDrive
{
    /// <summary>An item, also one in the trash; null when there is none.</summary>
    Task<CloudDriveItem?> FindAsync(long id, CancellationToken ct = default);

    /// <summary>Everything in a folder (null: the top of the drive); null when the folder is not there.</summary>
    Task<IReadOnlyList<CloudDriveItem>?> ListAsync(long? folderId, CancellationToken ct = default);

    /// <summary>The content of a file, or null when it is not there. The caller disposes it.</summary>
    Task<Stream?> OpenReadAsync(long id, CancellationToken ct = default);

    /// <summary>The changes since <paramref name="cursor"/> (empty: from the start, the whole drive as it is).</summary>
    Task<CloudDriveChanges> ChangesAsync(string cursor, CancellationToken ct = default);

    /// <summary>Waits until something changed after <paramref name="cursor"/>, at most <paramref name="timeout"/> (the Drive may wait shorter): whether it did.</summary>
    Task<bool> WaitAsync(string cursor, TimeSpan timeout, CancellationToken ct = default);

    /// <summary>A new folder; a name that is taken is <see cref="CloudDriveFailure.NameTaken"/>.</summary>
    Task<CloudDriveAnswer> CreateFolderAsync(long? parentId, string name, CancellationToken ct = default);

    /// <summary>A new file of <paramref name="size"/> bytes; a name that is taken is <see cref="CloudDriveFailure.NameTaken"/>.</summary>
    Task<CloudDriveAnswer> CreateFileAsync(long? parentId, string name, Stream content, long size, CancellationToken ct = default);

    /// <summary>A new version of <paramref name="size"/> bytes, only when the file is still at <paramref name="etag"/> (else <see cref="CloudDriveFailure.Changed"/>).</summary>
    Task<CloudDriveAnswer> WriteAsync(long id, string etag, Stream content, long size, CancellationToken ct = default);

    /// <summary>Another name in the same folder.</summary>
    Task<CloudDriveAnswer> RenameAsync(long id, string name, CancellationToken ct = default);

    /// <summary>Into another folder (null: the top).</summary>
    Task<CloudDriveAnswer> MoveAsync(long id, long? parentId, CancellationToken ct = default);

    /// <summary>Into the trash, with everything in it.</summary>
    Task<CloudDriveAnswer> TrashAsync(long id, CancellationToken ct = default);

    /// <summary>Out of the trash, back to where it was (the top when that is gone; a taken name gets a number).</summary>
    Task<CloudDriveAnswer> RestoreAsync(long id, CancellationToken ct = default);

    /// <summary>For good, with every version; only an item in the trash (else <see cref="CloudDriveFailure.Refused"/>). <see cref="CloudDriveFailure.None"/> when it is gone.</summary>
    Task<CloudDriveFailure> DeleteAsync(long id, CancellationToken ct = default);
}

/// <summary>
/// The way to the Drive of an account (scoped). A module asks only for an account whose data it works on and only after that person switched it on: the host checks the
/// grant, not the wish. Since 1.7 (a host of before has no such service).
/// </summary>
public interface ICloudDrives
{
    /// <summary>
    /// The own drive of the account for <paramref name="app"/> (the module's own app); null when the Drive or the app is switched off, the Drive does not let the app in
    /// (<see cref="ICloudModule.DriveApps"/>), or the account is gone or switched off.
    /// </summary>
    Task<ICloudDrive?> OpenAsync(long userId, string app, CancellationToken ct = default);
}
