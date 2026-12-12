using System.Text.Json;
using MatCloud.Apps.Do.Business;
using Microsoft.AspNetCore.Mvc;
using MatDo.Domain.Records;

namespace MatCloud.Apps.Do.Pages.Do;

/// <summary>
/// A project's form (new: without id): name, colour of MatDo's palette, the view the apps show, favourite, archived; its sections (rename, order,
/// delete, add). Saving merges per field with what a device changed meanwhile (the fields the page showed come back in <see cref="Shown"/>).
/// The inbox has only its sections.
/// </summary>
public sealed class ProjectEditModel : DoPageModel
{
    public TaskProject? Project { get; private set; }

    [BindProperty] public string Name { get; set; } = string.Empty;
    [BindProperty] public string Color { get; set; } = "#808080";
    [BindProperty] public bool IsFavorite { get; set; }
    [BindProperty] public bool IsArchived { get; set; }
    [BindProperty] public string View { get; set; } = ProjectViews.List;
    [BindProperty] public string? Shown { get; set; }
    [BindProperty] public long ShownRevision { get; set; }

    public async Task<IActionResult> OnGetAsync(string? id)
    {
        await LoadAsync();
        if (id is not null && List.Project(id) is null)
        {
            return NotFound();
        }

        Project = List.Project(id);
        if (Project is not null)
        {
            var fields = ProjectFields.Of(Project);
            (Name, Color, IsFavorite, IsArchived, View) = (fields.Name, fields.Color, fields.IsFavorite, fields.IsArchived, fields.View);
            Shown = JsonSerializer.Serialize(fields);
            ShownRevision = Project.Revision;
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync(string? id)
    {
        var shown = Shown is { Length: > 0 } ? JsonSerializer.Deserialize<ProjectFields>(Shown) : null;
        var outcome = await DoBook.SaveProjectAsync(Db, Actor, id, new ProjectFields(Name, Color, IsFavorite, IsArchived, View), shown, ShownRevision,
            DoClock.Now, HttpContext.RequestAborted);
        if (!outcome.Ok)
        {
            AddError(outcome.Field, outcome.Error);
            await LoadAsync();
            Project = List.Project(id);
            return Page();
        }

        Flash(outcome.Value!.Merged
            ? "Gespeichert – ein anderes Gerät hatte das Projekt inzwischen geändert; beide Änderungen sind jetzt darin."
            : id is null ? "Das Projekt ist angelegt – auch auf deinen Geräten." : "Gespeichert – auch auf deinen Geräten.");
        return Redirect("/Do/Project?id=" + Uri.EscapeDataString(outcome.Value.Id));
    }

    public async Task<IActionResult> OnPostDeleteAsync(string? id)
    {
        var outcome = await DoBook.DeleteProjectAsync(Db, Actor, id, DoClock.Now, HttpContext.RequestAborted);
        return After(outcome, outcome.Ok ? "/Do/Projects" : "/Do/ProjectEdit?id=" + Uri.EscapeDataString(id ?? string.Empty), outcome.Ok ? "Das Projekt ist gelöscht." : null);
    }

    public async Task<IActionResult> OnPostAddSectionAsync(string? id, string? sectionName)
        => Section(id, await DoBook.AddSectionAsync(Db, Actor, id, sectionName, DoClock.Now, HttpContext.RequestAborted), "Der Abschnitt ist angelegt.");

    public async Task<IActionResult> OnPostRenameSectionAsync(string? id, string? sectionId, string? sectionName)
        => Section(id, await DoBook.RenameSectionAsync(Db, Actor, id, sectionId, sectionName, DoClock.Now, HttpContext.RequestAborted), "Der Abschnitt ist umbenannt.");

    public async Task<IActionResult> OnPostMoveSectionAsync(string? id, string? sectionId, int step)
        => Section(id, await DoBook.MoveSectionAsync(Db, Actor, id, sectionId, step, DoClock.Now, HttpContext.RequestAborted), null);

    public async Task<IActionResult> OnPostDeleteSectionAsync(string? id, string? sectionId)
        => Section(id, await DoBook.DeleteSectionAsync(Db, Actor, id, sectionId, DoClock.Now, HttpContext.RequestAborted), "Der Abschnitt ist gelöscht; seine Aufgaben stehen jetzt ohne Abschnitt im Projekt.");

    private IActionResult Section(string? id, MatCloud.Core.Business.Outcome<string> outcome, string? success)
        => After(outcome, "/Do/ProjectEdit?id=" + Uri.EscapeDataString(id ?? string.Empty), success);
}
