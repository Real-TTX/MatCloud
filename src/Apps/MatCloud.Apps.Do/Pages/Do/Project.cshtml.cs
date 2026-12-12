using MatCloud.Apps.Do.Business;
using Microsoft.AspNetCore.Mvc;
using MatDo.Domain.Records;

namespace MatCloud.Apps.Do.Pages.Do;

/// <summary>The calendar of a project: the period shown, its days with their tasks, the tasks without a date, and the addresses of the pages around it.</summary>
public sealed class CalendarModel
{
    public required string Mode { get; init; }

    public required DateOnly Anchor { get; init; }

    public required string Title { get; init; }

    public required int Week { get; init; }

    public required IReadOnlyList<CalendarDay> Days { get; init; }

    public required IReadOnlyList<TaskRow> Undated { get; init; }

    /// <summary>The day whose tasks a phone lists under the month (the chosen one, else today in that month, else the first).</summary>
    public required DateOnly Selected { get; init; }

    /// <summary>The day a task is added on (the address's <c>add</c>, without the script): the quick add of the calendar opens with it.</summary>
    public DateOnly? AddOn { get; init; }

    /// <summary>Whether that quick add stands open (the address had <c>add</c>: a day, or <c>none</c> for a task without a date).</summary>
    public bool AddOpen { get; init; }

    /// <summary>The address of the calendar with another kind of period or another day (null: the same kind, today), the other parameters kept.</summary>
    public required Func<string?, DateOnly?, string> Url { get; init; }

    /// <summary>The address that opens the quick add on a day (null: without a date).</summary>
    public required Func<DateOnly?, string> AddUrl { get; init; }
}

/// <summary>
/// A project (<c>/Do/Project?id=</c>) or the inbox (<c>/Do/Inbox</c>) in its view (<c>view</c> of the project, chosen at the top and kept with the project,
/// so every device shows it – ThixDo docs/CONCEPT.md): the list (its sections with their open tasks, a quick add in each), the board (a column per section
/// plus "Ohne Abschnitt", cards moved by drag and drop or the keyboard) or the calendar (a month or a week by the due dates, the later dates of a repeating
/// task dimmed, the tasks without a date in a strip). Whether the calendar shows a month or a week is this browser's (a cookie), as on every device.
/// </summary>
public sealed class ProjectModel : DoPageModel
{
    /// <summary>The kind of period of the calendar this browser saw last.</summary>
    public const string CalendarCookie = "mc-do-cal";

    public TaskProject Project { get; private set; } = null!;

    public string View { get; private set; } = ProjectViews.List;

    public IReadOnlyList<TaskGroup> Groups { get; private set; } = [];

    public IReadOnlyList<BoardColumn> Board { get; private set; } = [];

    public CalendarModel? Calendar { get; private set; }

    public int Open => Groups.Sum(g => g.Rows.Count);

    /// <summary>The address of the page itself (the inbox or the project).</summary>
    public string Home => Project.IsInbox ? "/Do/Inbox" : "/Do/Project?id=" + Uri.EscapeDataString(Project.Id);

    public async Task<IActionResult> OnGetAsync(string? id, string? cal = null, string? date = null, string? day = null, string? add = null)
    {
        if (await FindAsync(id) is { } missing)
        {
            return missing;
        }

        Groups = DoViews.Project(List, Project);
        View = ProjectViews.Of(Project.View);
        if (View == ProjectViews.Board)
        {
            Board = DoViews.Board(List, Project);
        }
        else if (View == ProjectViews.Calendar)
        {
            BuildCalendar(cal, date, day, add);
        }

        return Page();
    }

    /// <summary>The view of the project, chosen at the top of its page (it is the project's: every device shows it).</summary>
    public async Task<IActionResult> OnPostViewAsync(string? id, string? view)
    {
        var inbox = IsInbox;
        var outcome = await DoBook.SetViewAsync(Db, Actor, inbox ? DoList.InboxId : id, view, DoClock.Now, HttpContext.RequestAborted);
        if (outcome.NotFound)
        {
            return NotFound();
        }

        if (!outcome.Ok)
        {
            FlashError(outcome.Error!);
        }

        return Redirect(inbox ? "/Do/Inbox" : "/Do/Project?id=" + Uri.EscapeDataString(id ?? string.Empty));
    }

    private bool IsInbox => Request.Path.StartsWithSegments("/Do/Inbox", StringComparison.OrdinalIgnoreCase);

    private async Task<IActionResult?> FindAsync(string? id)
    {
        await LoadAsync();
        var inbox = IsInbox;
        if ((inbox ? List.Inbox : List.Project(id)) is not { } project)
        {
            return NotFound();
        }

        if (!inbox && project.IsInbox)
        {
            return Redirect("/Do/Inbox");
        }

        Project = project;
        return null;
    }

    private void BuildCalendar(string? cal, string? date, string? day, string? add)
    {
        var mode = ProjectCalendar.ModeOf(cal ?? Request.Cookies[CalendarCookie]);
        if (cal is not null)
        {
            Response.Cookies.Append(CalendarCookie, mode, new CookieOptions
            {
                MaxAge = TimeSpan.FromDays(365), HttpOnly = true, SameSite = SameSiteMode.Lax, IsEssential = true, Secure = Request.IsHttps,
            });
        }

        var anchor = DoText.ParseIso(date) ?? Today;
        var (dated, undated) = DoViews.Calendar(List, Project);
        var days = ProjectCalendar.Days(mode, anchor, Today, dated, row => row.Task);
        var chosen = DoText.ParseIso(day);
        var selected = chosen is { } c && days.Any(d => d.Date == c && d.InPeriod) ? c
            : days.Any(d => d.Date == Today && d.InPeriod) ? Today
            : days.First(d => d.InPeriod).Date;
        var (from, to) = ProjectCalendar.Range(mode, anchor);
        var home = Home;

        string Url(string? m, DateOnly? at)
        {
            var query = $"{home}{(home.Contains('?') ? '&' : '?')}cal={m ?? mode}";
            return at is { } a ? $"{query}&date={DoText.Iso(a)}" : query;
        }

        string AddUrl(DateOnly? on) => Url(null, anchor) + "&add=" + (on is { } o ? DoText.Iso(o) : "none") + "#qa-cal";

        Calendar = new CalendarModel
        {
            Mode = mode,
            Anchor = anchor,
            Title = mode == ProjectCalendar.Week
                ? (from.Month == to.Month ? DoText.MonthYear(from) : $"{DoText.Short(from)} – {DoText.Short(to)} {to.Year}")
                : DoText.MonthYear(anchor),
            Week = ProjectCalendar.WeekNumber(from),
            Days = days,
            Undated = undated,
            Selected = selected,
            AddOn = DoText.ParseIso(add),
            AddOpen = add is not null,
            Url = Url,
            AddUrl = AddUrl,
        };
    }
}
