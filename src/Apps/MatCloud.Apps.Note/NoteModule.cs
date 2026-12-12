using MatCloud.Apps.Note.Api;
using MatCloud.Apps.Note.Business;
using MatCloud.Contract;
using MatCloud.Core.Business;
using MatCloud.Core.Data;
using MatCloud.Core.Modules;
using Microsoft.EntityFrameworkCore;

namespace MatCloud.Apps.Note;

/// <summary>
/// ThixNote in MatCloud: the notes of an account in the browser. No tables of its own: ThixNote keeps its notes in the general sync, and this module is a
/// web client of the same items (<see cref="UsesGeneralSync"/>). Pages <c>/Note</c> (list, a note, write); the live list waits on <c>/live/note/revision</c>.
/// </summary>
public sealed class NoteModule : ICloudModule
{
    public string AppId => CloudApps.Note;

    public string Home => "/Note";

    public string Icon => "file-text";

    public string MenuTitle => "Notizen";

    public string MenuPartial => "_NoteMenu";

    public long? MaxRequestBodyBytes => null;

    public bool UsesGeneralSync => true;

    /// <summary>
    /// A protected note becomes plain text only through a deliberate "Schutz aufheben", and its marker stays on the note while it stays plain
    /// (<see cref="NoteService.ReviewChange"/>).
    /// </summary>
    public SyncEntry? ReviewSyncChange(SyncEntry current, SyncEntry incoming)
        => NoteService.ReviewChange(SyncEntries.ToDto(current), SyncEntries.ToDto(incoming)) is { } stored ? SyncEntries.ToEntry(stored) : null;

    public void AddServices(IServiceCollection services)
    {
    }

    public void MapEndpoints(IEndpointRouteBuilder routes) => NoteEndpoints.Map(routes);

    public Task<int> MaintainAsync(IServiceProvider services, CancellationToken ct) => Task.FromResult(0);

    public async Task DeleteDataAsync(IServiceProvider services, long userId, CancellationToken ct)
        => await services.Db().SyncItems.Where(i => i.UserId == userId && i.App == AppId).ExecuteDeleteAsync(ct);

    public Task<AppUsage> UsageAsync(IServiceProvider services, long userId, CancellationToken ct) => SyncService.UsageAsync(services.Db(), userId, AppId, ct);

    public Task<AppUsage> TotalUsageAsync(IServiceProvider services, CancellationToken ct) => SyncService.TotalUsageAsync(services.Db(), AppId, ct);
}
