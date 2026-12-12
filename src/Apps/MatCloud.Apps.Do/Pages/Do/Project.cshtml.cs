using MatCloud.Apps.Do.Business;
using Microsoft.AspNetCore.Mvc;
using MatDo.Domain.Records;

namespace MatCloud.Apps.Do.Pages.Do;

/// <summary>A project (<c>/Do/Project?id=</c>) or the inbox (<c>/Do/Inbox</c>): its sections with their open tasks, a quick add in each.</summary>
public sealed class ProjectModel : DoPageModel
{
    public TaskProject Project { get; private set; } = null!;

    public IReadOnlyList<TaskGroup> Groups { get; private set; } = [];

    public int Open => Groups.Sum(g => g.Rows.Count);

    public async Task<IActionResult> OnGetAsync(string? id)
    {
        await LoadAsync();
        var inbox = Request.Path.StartsWithSegments("/Do/Inbox", StringComparison.OrdinalIgnoreCase);
        if ((inbox ? List.Inbox : List.Project(id)) is not { } project)
        {
            return NotFound();
        }

        if (!inbox && project.IsInbox)
        {
            return Redirect("/Do/Inbox");
        }

        Project = project;
        Groups = DoViews.Project(List, project);
        return Page();
    }
}
