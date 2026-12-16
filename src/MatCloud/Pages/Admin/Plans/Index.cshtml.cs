using MatCloud.Core.Business;
using MatCloud.Core.Web;

namespace MatCloud.Pages.Admin.Plans;

/// <summary>The plans: the space of the accounts (administrators only; the business layer checks it again).</summary>
public sealed class IndexModel : AppPageModel
{
    public IReadOnlyList<PlanView> Items { get; private set; } = [];

    public async Task OnGetAsync() => Items = await StorageService.PlansAsync(Db, Actor, HttpContext.RequestAborted);
}
