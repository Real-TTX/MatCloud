using MatDo.Domain.Records;
using MatDo.Domain.Parsing;
using MatDo.Domain.Texts;

namespace MatCloud.Apps.Do.Business;

/// <summary>Dates, priorities and repetitions of tasks in words, German (the texts of MatDo.Domain: "Heute", "Morgen", "Fr. 11. Dez.").</summary>
public static class DoText
{
    public static string Iso(DateOnly date) => Dates.Iso(date);

    public static DateOnly? ParseIso(string? text) => Dates.ParseIso(text);

    public static TimeOnly? ParseTime(string? text) => Dates.ParseTime(text);

    public static string Time(TimeOnly time) => Dates.Time(time);

    /// <summary>"Heute", "Morgen", "Freitag", "12. Dez." – with the time: "Morgen 09:30".</summary>
    public static string Due(DateOnly date, TimeOnly? time, DateOnly today) => Dates.Relative(date, time, today);

    public static string Relative(DateOnly date, DateOnly today) => Dates.Relative(date, today);

    /// <summary>"Mo. 14. Dez."</summary>
    public static string Short(DateOnly date) => Dates.Short(date);

    /// <summary>"Montag, 14. Dezember"</summary>
    public static string Long(DateOnly date) => Dates.Long(date);

    /// <summary>"Montag, 14. Dezember 2026" (a day of the calendar)</summary>
    public static string LongWithYear(DateOnly date) => Dates.Long(date, true);

    /// <summary>"Mo." (the head of a column of the calendar)</summary>
    public static string WeekdayShort(DateOnly date) => Dates.WeekdayShort(date);

    /// <summary>"Dezember 2026" (the title of a month of the calendar)</summary>
    public static string MonthYear(DateOnly date) => Dates.MonthYear(date);

    /// <summary>The heading of a day of Demnächst: "Heute · Sa. 12. Dez.", "Morgen · So. 13. Dez.", "Montag, 14. Dezember".</summary>
    public static string DayHeading(DateOnly date, DateOnly today) => (date.DayNumber - today.DayNumber) switch
    {
        0 => $"Heute · {Dates.Short(date)}",
        1 => $"Morgen · {Dates.Short(date)}",
        _ => Dates.Long(date),
    };

    /// <summary>How a date stands to today: overdue, today, tomorrow or later (the class of the date in a row).</summary>
    public static string DueClass(DateOnly date, DateOnly today) => (date.DayNumber - today.DayNumber) switch
    {
        < 0 => "mc-do-due--overdue",
        0 => "mc-do-due--today",
        1 => "mc-do-due--tomorrow",
        < 7 => "mc-do-due--week",
        _ => string.Empty,
    };

    public static string Priority(int priority) => priority is >= 1 and <= 3 ? $"Priorität {priority}" : "Keine Priorität";

    public static string Repeat(string? rule) => string.IsNullOrEmpty(rule) ? string.Empty : Recurrence.Describe(rule);

    /// <summary>The repeat choices of the task page for a due date (MatDo's presets), the rule of the task kept when it is another one.</summary>
    public static IReadOnlyList<(string Value, string Label)> RepeatChoices(DateOnly? due, string? current)
    {
        var choices = new List<(string, string)> { (string.Empty, "Wiederholt sich nicht") };
        choices.AddRange(Recurrence.Presets(due ?? DateOnly.FromDateTime(DateTime.Today)));
        if (!string.IsNullOrEmpty(current) && choices.All(c => c.Item1 != current))
        {
            choices.Add((current, Recurrence.Describe(current)));
        }

        return choices;
    }

    /// <summary>MatDo's colours of projects and labels with their German names.</summary>
    public static IReadOnlyList<(string Hex, string Name)> Colors => Palette.Colors;

    public static string ColorName(string hex) => Palette.NameOf(hex);

    /// <summary>The CSS class of a colour of the palette (no style attributes under the CSP): <c>mc-do-color--d03d33</c>.</summary>
    public static string ColorClass(string? hex)
        => Palette.IsColor(hex) ? "mc-do-color--" + hex!.TrimStart('#').ToLowerInvariant() : "mc-do-color--808080";

    /// <summary>The views a project can have in the apps.</summary>
    public static IReadOnlyList<(string Value, string Label)> Views { get; } =
        [(ProjectViews.List, "Liste"), (ProjectViews.Board, "Board"), (ProjectViews.Calendar, "Kalender")];

    public static string ViewName(string? view) => Views.FirstOrDefault(v => v.Value == ProjectViews.Of(view)).Label ?? "Liste";
}
