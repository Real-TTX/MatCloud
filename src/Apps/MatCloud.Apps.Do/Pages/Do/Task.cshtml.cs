using System.Text.Json;
using MatCloud.Apps.Do.Business;
using Microsoft.AspNetCore.Mvc;
using MatDo.Domain.Records;

namespace MatCloud.Apps.Do.Pages.Do;

/// <summary>
/// A task: its fields (title, description, project and section, date, time, repetition, deadline, priority, labels), check off or reopen, its sub-tasks
/// with their own quick add, its comments and the history of its check-offs. Saving merges per field with what a device changed meanwhile: the fields
/// the page showed come back in <see cref="Shown"/>, a field the person did not touch keeps the device's change (ThixDo CONCEPT.md › Conflicts).
/// </summary>
public sealed class TaskModel : DoPageModel
{
    public TaskItem Task { get; private set; } = null!;

    public IReadOnlyList<TaskItem> Parents { get; private set; } = [];

    public IReadOnlyList<TaskRow> SubTasks { get; private set; } = [];

    [BindProperty] public string TaskTitle { get; set; } = string.Empty;
    [BindProperty] public string? Description { get; set; }
    [BindProperty] public string Place { get; set; } = string.Empty;
    [BindProperty] public string? DueDate { get; set; }
    [BindProperty] public string? DueTime { get; set; }
    [BindProperty] public string? Recurrence { get; set; }
    [BindProperty] public string? DeadlineDate { get; set; }
    [BindProperty] public string Priority { get; set; } = "4";
    [BindProperty] public List<string> Labels { get; set; } = [];
    [BindProperty] public string? Shown { get; set; }
    [BindProperty] public long ShownRevision { get; set; }

    public async Task<IActionResult> OnGetAsync(string? id)
    {
        await LoadAsync();
        if (!Show(id))
        {
            return NotFound();
        }

        var fields = TaskFields.Of(Task);
        TaskTitle = fields.Content;
        Description = fields.Description;
        Place = fields.ProjectId + "|" + fields.SectionId;
        DueDate = fields.DueDate is { } due ? DoText.Iso(due) : null;
        DueTime = fields.DueTime is { } time ? DoText.Time(time) : null;
        Recurrence = fields.Recurrence;
        DeadlineDate = fields.DeadlineDate is { } deadline ? DoText.Iso(deadline) : null;
        Priority = fields.Priority.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Labels = [.. fields.Labels];
        Shown = JsonSerializer.Serialize(fields);
        ShownRevision = Task.Revision;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(string? id)
    {
        var shown = Shown is { Length: > 0 } ? JsonSerializer.Deserialize<TaskFields>(Shown) : null;
        var place = Place.Split('|', 2);
        var mine = new TaskFields(TaskTitle, Description, int.TryParse(Priority, out var p) ? p : 4, DoText.ParseIso(DueDate), DoText.ParseTime(DueTime),
            string.IsNullOrWhiteSpace(Recurrence) ? null : Recurrence, DoText.ParseIso(DeadlineDate), Labels, place[0], place.Length > 1 && place[1].Length > 0 ? place[1] : null);
        if (DueDate is { Length: > 0 } && mine.DueDate is null)
        {
            ModelState.AddModelError(nameof(DueDate), "Das Datum ist nicht lesbar.");
        }

        if (shown is null || !ModelState.IsValid)
        {
            ModelState.AddModelError(string.Empty, shown is null ? "Die Seite war unvollständig – lade sie neu." : "Bitte die markierten Felder prüfen.");
            return await AgainAsync(id);
        }

        var outcome = await DoBook.SaveTaskAsync(Db, Actor, id, mine, shown, ShownRevision, DoClock.Now, HttpContext.RequestAborted);
        if (!outcome.Ok)
        {
            AddError(outcome.Field switch { "ProjectId" or "SectionId" => nameof(Place), "Content" => nameof(TaskTitle), _ => outcome.Field }, outcome.Error);
            return await AgainAsync(id);
        }

        Flash(outcome.Value!.Merged
            ? "Gespeichert – ein anderes Gerät hatte die Aufgabe inzwischen geändert; beide Änderungen sind jetzt darin."
            : "Gespeichert – auch auf deinen Geräten.");
        return Redirect("/Do/Task?id=" + Uri.EscapeDataString(outcome.Value.Id));
    }

    public async Task<IActionResult> OnPostDeleteAsync(string? id)
    {
        var outcome = await DoBook.DeleteTaskAsync(Db, Actor, id, DoClock.Now, HttpContext.RequestAborted);
        if (!outcome.Ok)
        {
            FlashError(outcome.Error ?? "Die Aufgabe gibt es nicht mehr.");
            return Redirect("/Do");
        }

        Flash("Die Aufgabe ist gelöscht – auch auf deinen Geräten.");
        return Redirect(string.IsNullOrEmpty(outcome.Value) ? "/Do/Inbox" : "/Do/Task?id=" + Uri.EscapeDataString(outcome.Value));
    }

    public async Task<IActionResult> OnPostCommentAsync(string? id, string? comment)
    {
        var outcome = await DoBook.AddCommentAsync(Db, Actor, id, comment, Person, DoClock.Now, HttpContext.RequestAborted);
        if (!outcome.Ok)
        {
            FlashError(outcome.Error ?? "Die Aufgabe gibt es nicht mehr.");
        }

        return Redirect("/Do/Task?id=" + Uri.EscapeDataString(id ?? string.Empty));
    }

    public async Task<IActionResult> OnPostDeleteCommentAsync(string? id, string? commentId)
    {
        var outcome = await DoBook.DeleteCommentAsync(Db, Actor, id, commentId, DoClock.Now, HttpContext.RequestAborted);
        if (!outcome.Ok)
        {
            FlashError(outcome.Error ?? "Die Aufgabe gibt es nicht mehr.");
        }

        return Redirect("/Do/Task?id=" + Uri.EscapeDataString(id ?? string.Empty));
    }

    private async Task<IActionResult> AgainAsync(string? id)
    {
        await LoadAsync();
        return Show(id) ? Page() : NotFound();
    }

    private bool Show(string? id)
    {
        if (List.Task(id) is not { } task)
        {
            return false;
        }

        Task = task;
        Parents = DoViews.Parents(List, task);
        SubTasks = DoViews.SubTasks(List, task);
        return true;
    }
}
