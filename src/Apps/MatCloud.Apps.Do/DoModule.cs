using MatCloud.Apps.Do.Api;
using MatCloud.Contract;
using MatCloud.Core.Business;
using MatCloud.Core.Data;
using MatCloud.Core.Modules;
using Microsoft.EntityFrameworkCore;

namespace MatCloud.Apps.Do;

/// <summary>
/// MatDo in MatCloud: the tasks of an account in the browser (<c>/Do</c>). No tables of its own: MatDo's apps (ThixDo on Windows and macOS, MatDo for
/// iPhone) keep the account's cloud list in the general sync (<see cref="UsesGeneralSync"/>, collections <c>projects</c>, <c>labels</c>, <c>tasks</c>,
/// <c>settings</c>, <c>libraries</c>), and this module is a slim MatDo client on the same items: Eingang, Heute, Demnächst, projects with sections and
/// sub-tasks, labels, Erledigt, the quick add with MatDo's parser. Its pages show only while the app is on (the menu of the switcher follows the apps).
/// </summary>
public sealed class DoModule : ICloudModule
{
    public string AppId => CloudApps.Do;

    public string Home => "/Do";

    public string Icon => "check-square";

    public string MenuTitle => "Aufgaben";

    public string MenuPartial => "_DoMenu";

    public long? MaxRequestBodyBytes => null;

    public bool UsesGeneralSync => true;

    public void AddServices(IServiceCollection services)
    {
    }

    public void MapEndpoints(IEndpointRouteBuilder routes) => DoEndpoints.Map(routes);

    public Task<int> MaintainAsync(IServiceProvider services, CancellationToken ct) => Task.FromResult(0);

    public async Task DeleteDataAsync(IServiceProvider services, long userId, CancellationToken ct)
    {
        var db = services.Db();
        await db.SyncItems.Where(i => i.UserId == userId && i.App == AppId).ExecuteDeleteAsync(ct);
        RevisionSignals.Notify(Revisions.Stream(AppId, userId));
    }

    public Task<AppUsage> UsageAsync(IServiceProvider services, long userId, CancellationToken ct) => SyncService.UsageAsync(services.Db(), userId, AppId, ct);

    public Task<AppUsage> TotalUsageAsync(IServiceProvider services, CancellationToken ct) => SyncService.TotalUsageAsync(services.Db(), AppId, ct);
}
