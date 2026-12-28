using MatCloud.Core.Business;
using MatCloud.Core.Web;

namespace MatCloud.Pages;

/// <summary>
/// Speicher: only the apps in which the signed-in person keeps data of their own (as a user – an administrator too sees only their own), the
/// largest first, with the sums above and the space of their plan. An app they hid is here too: hiding frees nothing.
/// </summary>
public sealed class StorageModel(BackupStore backups) : AppPageModel
{
    public MyData Data { get; private set; } = new([], 0, 0, 0, null);

    /// <summary>The space of the person's plan (everything: every app and the backups).</summary>
    public AccountStorage? Storage { get; private set; }

    public async Task OnGetAsync()
    {
        Data = await AppService.MyDataAsync(Db, Actor, HttpContext.RequestAborted);
        Storage = await StorageService.OfAsync(Db, backups, Actor.UserId, HttpContext.RequestAborted);
    }
}
