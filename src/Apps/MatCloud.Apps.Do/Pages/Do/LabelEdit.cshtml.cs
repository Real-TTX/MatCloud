using System.Text.Json;
using MatCloud.Apps.Do.Business;
using Microsoft.AspNetCore.Mvc;
using MatDo.Domain.Records;

namespace MatCloud.Apps.Do.Pages.Do;

/// <summary>A label's form (new: without id): name, colour, favourite; saved merged per field like a project.</summary>
public sealed class LabelEditModel : DoPageModel
{
    public TaskLabel? Label { get; private set; }

    [BindProperty] public string Name { get; set; } = string.Empty;
    [BindProperty] public string Color { get; set; } = "#808080";
    [BindProperty] public bool IsFavorite { get; set; }
    [BindProperty] public string? Shown { get; set; }
    [BindProperty] public long ShownRevision { get; set; }

    public async Task<IActionResult> OnGetAsync(string? id)
    {
        await LoadAsync();
        if (id is not null && List.Label(id) is null)
        {
            return NotFound();
        }

        Label = List.Label(id);
        if (Label is not null)
        {
            var fields = LabelFields.Of(Label);
            (Name, Color, IsFavorite) = (fields.Name, fields.Color, fields.IsFavorite);
            Shown = JsonSerializer.Serialize(fields);
            ShownRevision = Label.Revision;
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync(string? id)
    {
        var shown = Shown is { Length: > 0 } ? JsonSerializer.Deserialize<LabelFields>(Shown) : null;
        var outcome = await DoBook.SaveLabelAsync(Db, Actor, id, new LabelFields(Name, Color, IsFavorite), shown, ShownRevision, DoClock.Now, HttpContext.RequestAborted);
        if (!outcome.Ok)
        {
            AddError(outcome.Field, outcome.Error);
            await LoadAsync();
            Label = List.Label(id);
            return Page();
        }

        Flash(outcome.Value!.Merged
            ? "Gespeichert – ein anderes Gerät hatte das Label inzwischen geändert; beide Änderungen sind jetzt darin."
            : id is null ? "Das Label ist angelegt – auch auf deinen Geräten." : "Gespeichert – auch auf deinen Geräten.");
        return Redirect("/Do/Label?id=" + Uri.EscapeDataString(outcome.Value.Id));
    }

    public async Task<IActionResult> OnPostDeleteAsync(string? id)
    {
        var outcome = await DoBook.DeleteLabelAsync(Db, Actor, id, DoClock.Now, HttpContext.RequestAborted);
        return After(outcome, outcome.Ok ? "/Do/Labels" : "/Do/LabelEdit?id=" + Uri.EscapeDataString(id ?? string.Empty), outcome.Ok ? "Das Label ist gelöscht." : null);
    }
}
