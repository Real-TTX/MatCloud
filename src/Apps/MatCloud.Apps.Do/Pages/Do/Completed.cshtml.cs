using MatCloud.Apps.Do.Business;
using MatCloud.Core.Web;

namespace MatCloud.Apps.Do.Pages.Do;

/// <summary>"Erledigt": every check-off, newest first, by day (a repeating task once per check-off); the newest check-off of a task can be taken back.</summary>
public sealed class CompletedModel : DoPageModel
{
    public const int PageSize = 50;

    public IReadOnlyList<DoneEntry> Entries { get; private set; } = [];

    public int Total { get; private set; }

    public PagerModel Pager { get; private set; } = null!;

    public async Task OnGetAsync()
    {
        await LoadAsync();
        var page = ListQuery.Page(Request);
        (Entries, Total) = DoViews.Completed(List, (page - 1) * PageSize, PageSize);
        Pager = new PagerModel { Page = page, PageSize = PageSize, Total = Total, Url = p => "/Do/Completed?page=" + p };
    }
}
