using MatCloud.Apps.Do.Business;
using Microsoft.AspNetCore.Mvc;
using MatDo.Domain.Records;

namespace MatCloud.Apps.Do.Pages.Do;

/// <summary>A label: its open tasks across the projects; the quick add gives a new task the label.</summary>
public sealed class LabelModel : DoPageModel
{
    public TaskLabel Label { get; private set; } = null!;

    public IReadOnlyList<TaskRow> Rows { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(string? id)
    {
        await LoadAsync();
        if (List.Label(id) is not { } label)
        {
            return NotFound();
        }

        Label = label;
        Rows = DoViews.OfLabel(List, label);
        return Page();
    }
}
