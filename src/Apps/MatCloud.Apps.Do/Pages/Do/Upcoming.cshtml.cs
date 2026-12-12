using MatCloud.Apps.Do.Business;

namespace MatCloud.Apps.Do.Pages.Do;

/// <summary>"Demnächst": the overdue tasks, then every day of the next two weeks with its tasks and a quick add for that day.</summary>
public sealed class UpcomingModel : DoPageModel
{
    public IReadOnlyList<TaskRow> Overdue { get; private set; } = [];

    public IReadOnlyList<TaskGroup> Days { get; private set; } = [];

    public async Task OnGetAsync()
    {
        await LoadAsync();
        (Overdue, Days) = DoViews.Upcoming(List, Today);
    }
}
