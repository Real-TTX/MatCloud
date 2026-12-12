using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MatCloud.Contract;
using ThixDo.Core.Files;
using ThixDo.Core.Models;

namespace MatCloud.Apps.Do.Business;

/// <summary>
/// The cloud list of an account as MatDo's apps keep it in the general sync (ThixDo docs/FORMAT.md › ThixCloud): every project, label and task one item
/// (key = its id, data = its JSON), the settings in <c>settings/settings</c>. Read at once – a list is small – with the time each item was written (a
/// change is stamped later than the item it was made from, so it wins the cloud's "last writer wins"). Records a client of a newer format wrote are
/// shown, never written (<see cref="IsReadOnly"/>).
/// </summary>
public sealed class DoList
{
    public const string ProjectCollection = "projects";
    public const string LabelCollection = "labels";
    public const string TaskCollection = "tasks";
    public const string SettingsCollection = "settings";

    /// <summary>The id of the inbox of a folder or cloud list (FORMAT.md › Project): two devices that start a list write the same record.</summary>
    public const string InboxId = "inbox";

    /// <summary>The name of the inbox (stored as "Eingang", shown in the language of the app).</summary>
    public const string InboxName = "Eingang";

    /// <summary>What MatCloud writes into <c>updatedBy</c> (a device writes its computer name).</summary>
    public const string WrittenBy = "MatCloud";

    internal static readonly JsonSerializerOptions Compact = new(LibraryFiles.Options) { WriteIndented = false };

    private readonly Dictionary<string, DateTimeOffset> _stamps;

    internal DoList(IReadOnlyList<TaskProject> projects, IReadOnlyList<TaskLabel> labels, IReadOnlyList<TaskItem> tasks, ListSettings settings,
        Dictionary<string, DateTimeOffset> stamps, long latest)
    {
        StoredProjects = projects;
        Labels = labels;
        Tasks = tasks;
        Settings = settings;
        _stamps = stamps;
        Latest = latest;
        Inbox = projects.Where(p => p.IsInbox).OrderBy(p => p.Id != InboxId).ThenBy(p => p.Id, StringComparer.Ordinal).FirstOrDefault()
            ?? NewInbox();
        InboxIsStored = projects.Any(p => p.Id == Inbox.Id);
    }

    /// <summary>The projects as stored (the inbox only when a device or this cloud wrote it).</summary>
    public IReadOnlyList<TaskProject> StoredProjects { get; }

    public IReadOnlyList<TaskLabel> Labels { get; }

    public IReadOnlyList<TaskItem> Tasks { get; }

    public ListSettings Settings { get; }

    /// <summary>The revision of the account's stream of the app (the live pages wait for a newer one).</summary>
    public long Latest { get; }

    /// <summary>The inbox of the list: the stored one, or the one a new list starts with (written with the first task that goes into it).</summary>
    public TaskProject Inbox { get; }

    public bool InboxIsStored { get; }

    /// <summary>The projects that are not the inbox and not archived: favourites first, then in their order and by name.</summary>
    public IReadOnlyList<TaskProject> ActiveProjects
        => [.. StoredProjects.Where(p => !p.IsInbox && !p.IsArchived).OrderBy(p => p.SortOrder).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)];

    public IReadOnlyList<TaskProject> ArchivedProjects
        => [.. StoredProjects.Where(p => !p.IsInbox && p.IsArchived).OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)];

    /// <summary>The projects a task can go into: the inbox first, then the active ones.</summary>
    public IReadOnlyList<TaskProject> Targets => [Inbox, .. ActiveProjects];

    /// <summary>Favourites first, then in their order and by name (as ThixDo's labels).</summary>
    public IReadOnlyList<TaskLabel> SortedLabels
        => [.. Labels.OrderByDescending(l => l.IsFavorite).ThenBy(l => l.SortOrder).ThenBy(l => l.Name, StringComparer.CurrentCultureIgnoreCase)];

    public TaskProject? Project(string? id)
        => id is null ? null : id == Inbox.Id ? Inbox : StoredProjects.FirstOrDefault(p => p.Id == id);

    public TaskLabel? Label(string? id) => id is null ? null : Labels.FirstOrDefault(l => l.Id == id);

    public TaskLabel? LabelNamed(string name)
        => Labels.FirstOrDefault(l => l.Name.Equals(name.Trim().TrimStart('@'), StringComparison.CurrentCultureIgnoreCase));

    public TaskItem? Task(string? id) => id is null ? null : Tasks.FirstOrDefault(t => t.Id == id);

    /// <summary>The project a task is shown in: its own; the inbox for a task of a second inbox or of a project that is not in the list.</summary>
    public TaskProject ProjectOf(TaskItem task)
        => StoredProjects.FirstOrDefault(p => p.Id == task.ProjectId) is { IsInbox: false } project ? project : Inbox;

    public bool IsInInbox(TaskItem task) => ProjectOf(task).Id == Inbox.Id;

    public static string NameOf(TaskProject project) => project.IsInbox ? InboxName : project.Name;

    /// <summary>A record of a newer format than this MatCloud knows: shown, not written.</summary>
    public static bool IsReadOnly(ITaskRecord record) => record.FormatVersion > LibraryLayout.FormatVersion;

    /// <summary>The time the item of a record was written (null: not stored yet).</summary>
    internal DateTimeOffset? StampOf(string collection, string id) => _stamps.TryGetValue(collection + "/" + id, out var at) ? at : null;

    /// <summary>The time a change of an item is stamped with: now, or just after the item it was made from (a device's clock may be ahead).</summary>
    internal DateTimeOffset NextStamp(string collection, string id, DateTimeOffset now)
        => StampOf(collection, id) is { } before && before >= now ? before.AddMilliseconds(1) : now;

    /// <summary>A list starts with its inbox, stamped 1970 so that the inbox of any device (with its sections) wins over it (as ThixDo's).</summary>
    private static TaskProject NewInbox() => new()
    {
        Id = InboxId,
        Name = InboxName,
        IsInbox = true,
        Color = "#808080",
        UpdatedAt = DateTimeOffset.UnixEpoch,
        UpdatedBy = WrittenBy,
    };

    // ---- reading ----

    /// <summary>The list read from the items (tombstones left out; an item that cannot be read is left out, it stays as it is in the cloud).</summary>
    internal static DoList From(IEnumerable<SyncItemDto> items, long latest)
    {
        var projects = new List<TaskProject>();
        var labels = new List<TaskLabel>();
        var tasks = new List<TaskItem>();
        var settings = ListSettings.Default;
        var stamps = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            if (item.IsDeleted || item.Data is null)
            {
                continue;
            }

            try
            {
                switch (item.Collection)
                {
                    case ProjectCollection when Read<TaskProject>(item) is { } project:
                        projects.Add(project);
                        break;
                    case LabelCollection when Read<TaskLabel>(item) is { } label:
                        labels.Add(label);
                        break;
                    case TaskCollection when Read<TaskItem>(item) is { } task:
                        tasks.Add(task);
                        break;
                    case SettingsCollection when item.Key == ListSettings.SettingsId && JsonSerializer.Deserialize<ListSettings>(item.Data, LibraryFiles.Options) is { } read:
                        settings = read;
                        break;
                    default:
                        continue;
                }

                stamps[item.Collection + "/" + item.Key] = item.UpdatedAt;
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException or FormatException)
            {
                // a record this MatCloud cannot read stays in the cloud as it is
            }
        }

        return new DoList(projects, labels, tasks, settings, stamps, latest);
    }

    /// <summary>A record whose id is the key of its item (another id: not a record of this list).</summary>
    private static T? Read<T>(SyncItemDto item)
        where T : class, ITaskRecord
        => JsonSerializer.Deserialize<T>(item.Data!, LibraryFiles.Options) is { } record && record.Id == item.Key ? record : null;

    // ---- writing ----

    /// <summary>The item of a record: its compact JSON (unknown fields kept), the hash ThixDo computes, the time of the record.</summary>
    internal static SyncItemDto ItemOf<T>(string collection, T record)
        where T : ITaskRecord
    {
        var json = JsonSerializer.Serialize(record, Compact);
        return new SyncItemDto { Collection = collection, Key = record.Id, Data = json, ContentHash = Hash(json), UpdatedAt = record.UpdatedAt };
    }

    internal static SyncItemDto Tombstone(string collection, string id, DateTimeOffset at)
        => new() { Collection = collection, Key = id, IsDeleted = true, UpdatedAt = at };

    /// <summary>SHA-256 hex of the record's compact text, read and written again (ThixDo's <c>CloudRecordMirror.Hash</c>): the same record, the same hash.</summary>
    internal static string Hash(string data)
    {
        try
        {
            data = JsonNode.Parse(data)?.ToJsonString(Compact) ?? data;
        }
        catch (JsonException)
        {
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(data)));
    }

    public static string CollectionOf(ITaskRecord record) => record switch
    {
        TaskProject => ProjectCollection,
        TaskLabel => LabelCollection,
        _ => TaskCollection,
    };

    /// <summary>The app's id in MatCloud.</summary>
    public const string App = CloudApps.Do;
}
