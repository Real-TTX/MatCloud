using MatCloud.Apps.Do.Business;
using MatCloud.Core.Business;
using MatCloud.Core.Web;
using MatCloud.Contract;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using MatDo.Domain.Records;

namespace MatCloud.Apps.Do.Pages.Do;

/// <summary>
/// A list of task rows (the partial _DoTasks): what each row shows and where its actions return to. A column of the board (<paramref name="Board"/>) has
/// cards: the list is there when it is empty too (a place to drop), each card has the handle that moves it, its section is <paramref name="Section"/>.
/// </summary>
public sealed record DoTaskListModel(IReadOnlyList<TaskRow> Rows, DateOnly Today, string ReturnUrl, bool ShowProject = true, bool ShowDate = true,
    string? Empty = null, string? Label = null, bool Board = false, string? Section = null);

/// <summary>
/// A quick add editor (the partial _DoQuickAdd): its id, where it stands (the defaults) and where it returns to. With <paramref name="ShowDue"/> it says
/// the day it adds on (the calendar: do-views.js sets the day when a day of the calendar is chosen).
/// </summary>
public sealed record DoQuickAddModel(string Id, string ReturnUrl, QuickAddDefaults Defaults, string AddLabel = "Aufgabe hinzufügen", bool Open = false,
    string Placeholder = "z. B. Angebot schreiben morgen 9 Uhr #Arbeit @wichtig p1", bool ShowDue = false);

/// <summary>
/// What every page of MatDo has: the list of the account read once per request (the menu reads the same one), today, and the address the actions of
/// the page return to. A page of an app that is switched off is not there (404; the business layer checks again).
/// </summary>
public abstract class DoPageModel : AppPageModel
{
    public DoList List { get; private set; } = null!;

    public DateOnly Today { get; } = DoClock.Today;

    public string ReturnUrl => Request.Path + Request.QueryString;

    public override async Task OnPageHandlerExecutionAsync(PageHandlerExecutingContext context, PageHandlerExecutionDelegate next)
    {
        if (!await AppService.IsEnabledAsync(Db, CloudApps.Do, HttpContext.RequestAborted))
        {
            context.Result = NotFound();
            return;
        }

        try
        {
            await next();
        }
        catch (NotAllowedException)
        {
            context.Result = NotFound();
        }
    }

    /// <summary>The name a check-off and a comment are written with: the person's.</summary>
    protected string Person => Me.DisplayName.Length > 0 ? Me.DisplayName : "MatCloud";

    protected async Task LoadAsync()
    {
        List = await DoBook.LoadAsync(Db, Actor, HttpContext.RequestAborted);
        HttpContext.Items[DoMenu.ListKey] = List;
    }

    /// <summary>The message of an outcome after a redirect: the error, or nothing.</summary>
    protected IActionResult After<T>(Outcome<T> outcome, string fallback, string? success = null)
    {
        if (outcome.NotFound)
        {
            FlashError("Das gibt es nicht mehr – es wurde auf einem anderen Gerät gelöscht.");
        }
        else if (!outcome.Ok)
        {
            FlashError(outcome.Error!);
        }
        else if (success is not null)
        {
            Flash(success);
        }

        return Back(Request.Form["ReturnUrl"], fallback);
    }
}

/// <summary>The menu of MatDo reads the list of the page (or once on its own, on a page that has none).</summary>
public static class DoMenu
{
    public const string ListKey = "MatDo.List";
}
