using MatCloud.Core.Business;
using MatCloud.Core.Web;

namespace MatCloud.Pages.Apps;

/// <summary>
/// Apps und Daten: only the apps in which the signed-in person keeps data of their own (as a user – an administrator too sees only their own), the
/// largest first, with the sums above.
/// </summary>
public sealed class IndexModel : AppPageModel
{
    public MyData Data { get; private set; } = new([], 0, 0, 0, null);

    public async Task OnGetAsync() => Data = await AppService.MyDataAsync(Db, Actor, HttpContext.RequestAborted);
}
