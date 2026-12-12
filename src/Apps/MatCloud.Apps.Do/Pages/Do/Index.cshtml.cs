using MatCloud.Apps.Do.Business;
using Microsoft.AspNetCore.Mvc;

namespace MatCloud.Apps.Do.Pages.Do;

/// <summary>"Heute": the overdue tasks (all onto today with one button) and those of today; the quick add makes a task for today.</summary>
public sealed class IndexModel : DoPageModel
{
    public IReadOnlyList<TaskRow> Overdue { get; private set; } = [];

    public IReadOnlyList<TaskRow> Due { get; private set; } = [];

    public async Task OnGetAsync()
    {
        await LoadAsync();
        (Overdue, Due) = DoViews.Today(List, Today);
    }

    public async Task<IActionResult> OnPostRescheduleAsync()
    {
        var outcome = await DoBook.RescheduleOverdueAsync(Db, Actor, Today, DoClock.Now, HttpContext.RequestAborted);
        if (outcome.Ok)
        {
            Flash(outcome.Value == 1 ? "1 Aufgabe steht jetzt auf heute." : $"{outcome.Value} Aufgaben stehen jetzt auf heute.");
        }
        else
        {
            FlashError(outcome.Error ?? "Das hat nicht geklappt.");
        }

        return RedirectToPage();
    }
}
