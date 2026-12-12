using MatCloud.Apps.Do.Business;
using MatCloud.Core.Web;

namespace MatCloud.Apps.Do.Pages.Do;

/// <summary>"Suche": the open tasks whose title or description contains the text.</summary>
public sealed class SearchModel : DoPageModel
{
    public string? Query { get; private set; }

    public IReadOnlyList<TaskRow> Rows { get; private set; } = [];

    public async Task OnGetAsync()
    {
        await LoadAsync();
        Query = ListQuery.Text(Request, "q");
        if (Query is not null)
        {
            Rows = DoViews.Search(List, Query);
        }
    }
}
