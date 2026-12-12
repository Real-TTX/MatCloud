using MatCloud.Apps.Do.Business;
using Microsoft.AspNetCore.Mvc;

namespace MatCloud.Apps.Do.Pages.Do;

/// <summary>
/// The actions of the rows and of the quick add (posted from every page of MatDo, back to where they came from): add, check off, reopen, another day,
/// a day of the calendar, a card of the board, delete. do.js and do-views.js send them in the background (they then only need the status); without the script every form works as it is.
/// </summary>
public sealed class ActModel : DoPageModel
{
    public IActionResult OnGet() => Redirect("/Do");

    public async Task<IActionResult> OnPostAddAsync(string? text, string? projectId, string? sectionId, string? dueDate, string? labelId, string? parentId)
    {
        var defaults = new QuickAddDefaults(Blank(projectId), Blank(sectionId), DoText.ParseIso(dueDate), Blank(labelId), Blank(parentId));
        var outcome = await DoBook.QuickAddAsync(Db, Actor, text, defaults, Today, DoClock.Now, HttpContext.RequestAborted);
        if (outcome.Ok)
        {
            TempData["DoAdded"] = outcome.Value;
        }

        return After(outcome, "/Do", outcome.Ok ? "Die Aufgabe ist angelegt – auch auf deinen Geräten." : null);
    }

    public async Task<IActionResult> OnPostCompleteAsync(string? id)
        => Quiet(await DoBook.CompleteAsync(Db, Actor, id, Person, Today, DoClock.Now, HttpContext.RequestAborted));

    public async Task<IActionResult> OnPostReopenAsync(string? id)
        => Quiet(await DoBook.ReopenAsync(Db, Actor, id, DoClock.Now, HttpContext.RequestAborted));

    public async Task<IActionResult> OnPostDueAsync(string? id, string? day)
    {
        DateOnly? due = day switch
        {
            "today" => Today,
            "tomorrow" => Today.AddDays(1),
            "none" => null,
            _ => DoText.ParseIso(day) ?? Today,
        };
        return Quiet(await DoBook.SetDueAsync(Db, Actor, id, due, DoClock.Now, HttpContext.RequestAborted));
    }

    /// <summary>A task dropped on a day of the calendar (exactly that day, time and repetition stay) or on "Ohne Datum" (empty: the date goes).</summary>
    public async Task<IActionResult> OnPostDayAsync(string? id, string? day)
        => Quiet(await DoBook.SetDueAsync(Db, Actor, id, DoText.ParseIso(day), DoClock.Now, HttpContext.RequestAborted, exact: true));

    /// <summary>A card of the board put down: its section (empty: none) and the order of its column (the ids of the cards, top first).</summary>
    public async Task<IActionResult> OnPostMoveAsync(string? id, string? sectionId, string[]? order)
        => Quiet(await DoBook.MoveTaskAsync(Db, Actor, id, sectionId, order, DoClock.Now, HttpContext.RequestAborted));

    public async Task<IActionResult> OnPostDeleteAsync(string? id)
    {
        var outcome = await DoBook.DeleteTaskAsync(Db, Actor, id, DoClock.Now, HttpContext.RequestAborted);
        var parent = outcome.Value;
        return After(outcome, string.IsNullOrEmpty(parent) ? "/Do" : "/Do/Task?id=" + Uri.EscapeDataString(parent), outcome.Ok ? "Die Aufgabe ist gelöscht." : null);
    }

    /// <summary>A row's action: the script only needs the status (204, or 409 with the message); a form without it goes back.</summary>
    private IActionResult Quiet(MatCloud.Core.Business.Outcome<string> outcome)
    {
        if (Request.Headers["X-Requested-With"] == "fetch")
        {
            return outcome.Ok ? new NoContentResult() : new ObjectResult(new { message = outcome.Error ?? "Das gibt es nicht mehr." }) { StatusCode = StatusCodes.Status409Conflict };
        }

        return After(outcome, "/Do");
    }

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
