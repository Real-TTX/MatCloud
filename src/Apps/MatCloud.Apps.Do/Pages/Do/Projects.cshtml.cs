namespace MatCloud.Apps.Do.Pages.Do;

/// <summary>"Projekte": the inbox, the projects (favourites marked) with their open tasks, sections and view, the archived ones below.</summary>
public sealed class ProjectsModel : DoPageModel
{
    public Task OnGetAsync() => LoadAsync();
}
