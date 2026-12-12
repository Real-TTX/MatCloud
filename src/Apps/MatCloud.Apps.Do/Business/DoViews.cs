using MatDo.Domain.Records;

namespace MatCloud.Apps.Do.Business;

/// <summary>One row of a list of tasks: the task, how deep it stands under its parent, its project and labels, what lies under it.</summary>
public sealed record TaskRow(TaskItem Task, TaskProject Project, IReadOnlyList<TaskLabel> Labels, int Depth, int Children, int SubTasks, int SubTasksDone)
{
    public string ProjectName => DoList.NameOf(Project);

    public bool InInbox => Project.IsInbox;
}

/// <summary>A heading with its rows: a section of a project, a day of Demnächst, a day of Erledigt.</summary>
public sealed record TaskGroup(string Key, string Title, IReadOnlyList<TaskRow> Rows, ProjectSection? Section = null, DateOnly? Day = null);

/// <summary>One check-off in Erledigt: the task and the completion (null for a task completed without one, by an older client).</summary>
public sealed record DoneEntry(TaskItem Task, TaskProject Project, TaskCompletion? Completion, DateTimeOffset At)
{
    /// <summary>Only the newest check-off of a task can be taken back (ThixDo's <c>TaskRules.Reopen</c>).</summary>
    public bool CanReopen { get; init; }
}

/// <summary>A column of the board of a project: a section (null: the tasks without one, or in a section that is gone) and its cards – the top tasks, their sub-tasks counted on them.</summary>
public sealed record BoardColumn(ProjectSection? Section, IReadOnlyList<TaskRow> Cards)
{
    public string Key => Section?.Id ?? "none";

    public string Name => Section?.Name ?? "Ohne Abschnitt";
}

/// <summary>The numbers of the menu: open tasks in the inbox, due today (overdue among them), open per project.</summary>
public sealed record DoCounts(int Inbox, int Today, int Overdue, int Upcoming, IReadOnlyDictionary<string, int> PerProject);

/// <summary>
/// The views of MatDo (ThixDo docs/CONCEPT.md, MatDo's pages): Eingang, Heute (with the overdue ones), Demnächst (14 days), a project with its sections and
/// sub-tasks, a label, Erledigt. Pure: everything comes in – the list and the day (the person's day: the dates of tasks are floating).
/// </summary>
public static class DoViews
{
    public const int UpcomingDays = 14;

    public static DoCounts Counts(DoList list, DateOnly today)
    {
        var open = list.Tasks.Where(t => !t.IsCompleted).ToList();
        var perProject = open.GroupBy(t => list.ProjectOf(t).Id).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        return new DoCounts(
            perProject.GetValueOrDefault(list.Inbox.Id),
            open.Count(t => t.DueDate is { } due && due <= today),
            open.Count(t => t.DueDate is { } due && due < today),
            open.Count(t => t.DueDate is { } due && due >= today && due < today.AddDays(UpcomingDays)),
            perProject);
    }

    /// <summary>A project (the inbox too): the tasks without a section first, then each section in its order; sub-tasks under their task.</summary>
    public static IReadOnlyList<TaskGroup> Project(DoList list, TaskProject project)
    {
        var tasks = list.Tasks.Where(t => !t.IsCompleted && list.ProjectOf(t).Id == project.Id).ToList();
        var sections = project.Sections.OrderBy(s => s.SortOrder).ToList();
        var known = sections.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        var groups = new List<TaskGroup>
        {
            new("", string.Empty, Tree(list, tasks.Where(t => t.SectionId is null || !known.Contains(t.SectionId)).ToList())),
        };
        foreach (var section in sections)
        {
            groups.Add(new TaskGroup(section.Id, section.Name, Tree(list, tasks.Where(t => t.SectionId == section.Id).ToList()), section));
        }

        return groups;
    }

    /// <summary>The board of a project (ThixDo CONCEPT.md › Board): a column for the tasks without a section, then one per section; a card is a top task.</summary>
    public static IReadOnlyList<BoardColumn> Board(DoList list, TaskProject project)
        => [.. Project(list, project).Select(g => new BoardColumn(g.Section, [.. g.Rows.Where(r => r.Depth == 0)]))];

    /// <summary>The open tasks of a project for its calendar: every task with its date (sub-tasks too), and those without a date that stand on their own.</summary>
    public static (IReadOnlyList<TaskRow> Dated, IReadOnlyList<TaskRow> Undated) Calendar(DoList list, TaskProject project)
    {
        var rows = Project(list, project).SelectMany(g => g.Rows).ToList();
        return (rows, [.. rows.Where(r => r.Task.DueDate is null && r.Depth == 0)]);
    }

    /// <summary>Heute: the overdue tasks (oldest first) and those of today (with a time first, then by priority and order).</summary>
    public static (IReadOnlyList<TaskRow> Overdue, IReadOnlyList<TaskRow> Today) Today(DoList list, DateOnly today)
    {
        var open = list.Tasks.Where(t => !t.IsCompleted && t.DueDate is not null).ToList();
        return (Flat(list, Ordered(open.Where(t => t.DueDate < today))), Flat(list, Ordered(open.Where(t => t.DueDate == today))));
    }

    /// <summary>Demnächst: the overdue tasks, then the next <see cref="UpcomingDays"/> days from today, every day with its tasks (an empty day too).</summary>
    public static (IReadOnlyList<TaskRow> Overdue, IReadOnlyList<TaskGroup> Days) Upcoming(DoList list, DateOnly today)
    {
        var open = list.Tasks.Where(t => !t.IsCompleted && t.DueDate is not null).ToList();
        var days = new List<TaskGroup>();
        for (var i = 0; i < UpcomingDays; i++)
        {
            var day = today.AddDays(i);
            days.Add(new TaskGroup(DoText.Iso(day), DoText.DayHeading(day, today), Flat(list, Ordered(open.Where(t => t.DueDate == day))), Day: day));
        }

        return (Flat(list, Ordered(open.Where(t => t.DueDate < today))), days);
    }

    /// <summary>The open tasks of a label, by project and order.</summary>
    public static IReadOnlyList<TaskRow> OfLabel(DoList list, TaskLabel label)
        => Flat(list, list.Tasks.Where(t => !t.IsCompleted && t.Labels.Contains(label.Id))
            .OrderBy(t => list.ProjectOf(t).IsInbox ? 0 : 1).ThenBy(t => list.ProjectOf(t).SortOrder).ThenBy(t => t.DueDate ?? DateOnly.MaxValue)
            .ThenBy(t => t.SortOrder));

    /// <summary>The open tasks whose title or description contains the text.</summary>
    public static IReadOnlyList<TaskRow> Search(DoList list, string text)
        => Flat(list, Ordered(list.Tasks.Where(t => !t.IsCompleted
            && (t.Content.Contains(text, StringComparison.CurrentCultureIgnoreCase) || t.Description?.Contains(text, StringComparison.CurrentCultureIgnoreCase) == true))));

    /// <summary>
    /// Erledigt: every check-off, newest first (a repeating task once per check-off), the completed tasks without one by their time; a page of them and how
    /// many there are.
    /// </summary>
    public static (IReadOnlyList<DoneEntry> Page, int Total) Completed(DoList list, int offset, int limit)
    {
        var entries = new List<DoneEntry>();
        foreach (var task in list.Tasks)
        {
            var project = list.ProjectOf(task);
            var newest = true;
            foreach (var completion in task.Completions)
            {
                entries.Add(new DoneEntry(task, project, completion, completion.At) { CanReopen = newest && (task.IsCompleted || completion.NextDue is not null) });
                newest = false;
            }

            if (task.Completions.Count == 0 && task.IsCompleted)
            {
                entries.Add(new DoneEntry(task, project, null, task.CompletedAt ?? task.UpdatedAt) { CanReopen = true });
            }
        }

        var ordered = entries.OrderByDescending(e => e.At).ThenBy(e => e.Task.Id, StringComparer.Ordinal).ToList();
        return ([.. ordered.Skip(Math.Max(0, offset)).Take(Math.Max(1, limit))], ordered.Count);
    }

    /// <summary>The sub-tasks of a task as rows (open first, every depth).</summary>
    public static IReadOnlyList<TaskRow> SubTasks(DoList list, TaskItem task)
    {
        var children = list.Tasks.Where(t => t.ParentId == task.Id).ToList();
        var rows = new List<TaskRow>();
        foreach (var child in children.OrderBy(t => t.IsCompleted).ThenBy(t => t.SortOrder).ThenBy(t => t.CreatedAt))
        {
            Add(list, rows, child, list.Tasks.ToLookup(t => t.ParentId ?? string.Empty, StringComparer.Ordinal), 0, includeDone: true);
        }

        return rows;
    }

    /// <summary>The tasks above a task (its parent, the parent's parent …), the top first.</summary>
    public static IReadOnlyList<TaskItem> Parents(DoList list, TaskItem task)
    {
        var result = new List<TaskItem>();
        var seen = new HashSet<string>(StringComparer.Ordinal) { task.Id };
        var current = list.Task(task.ParentId);
        while (current is not null && seen.Add(current.Id))
        {
            result.Insert(0, current);
            current = list.Task(current.ParentId);
        }

        return result;
    }

    // ---- rows ----

    /// <summary>Date, then time (a task with a time before one without), priority, order, creation.</summary>
    private static IEnumerable<TaskItem> Ordered(IEnumerable<TaskItem> tasks)
        => tasks.OrderBy(t => t.DueDate ?? DateOnly.MaxValue).ThenBy(t => t.DueTime ?? TimeOnly.MaxValue).ThenBy(t => t.Priority)
            .ThenBy(t => t.SortOrder).ThenBy(t => t.CreatedAt);

    private static List<TaskRow> Flat(DoList list, IEnumerable<TaskItem> tasks)
    {
        var byParent = list.Tasks.ToLookup(t => t.ParentId ?? string.Empty, StringComparer.Ordinal);
        return [.. tasks.Select(t => Row(list, t, 0, byParent))];
    }

    /// <summary>The tasks of a group as a tree: a task whose parent is not in the group is a top task; under each its open sub-tasks of the group.</summary>
    private static List<TaskRow> Tree(DoList list, List<TaskItem> tasks)
    {
        var ids = tasks.Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        var byParent = tasks.ToLookup(t => t.ParentId ?? string.Empty, StringComparer.Ordinal);
        var all = list.Tasks.ToLookup(t => t.ParentId ?? string.Empty, StringComparer.Ordinal);
        var rows = new List<TaskRow>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var top in tasks.Where(t => t.ParentId is null || !ids.Contains(t.ParentId)).OrderBy(t => t.SortOrder).ThenBy(t => t.CreatedAt))
        {
            AddTree(list, rows, top, byParent, all, 0, seen);
        }

        return rows;
    }

    private static void AddTree(DoList list, List<TaskRow> rows, TaskItem task, ILookup<string, TaskItem> byParent, ILookup<string, TaskItem> all, int depth, HashSet<string> seen)
    {
        if (!seen.Add(task.Id))
        {
            return;
        }

        rows.Add(Row(list, task, depth, all));
        foreach (var child in byParent[task.Id].OrderBy(t => t.SortOrder).ThenBy(t => t.CreatedAt))
        {
            AddTree(list, rows, child, byParent, all, depth + 1, seen);
        }
    }

    private static void Add(DoList list, List<TaskRow> rows, TaskItem task, ILookup<string, TaskItem> byParent, int depth, bool includeDone)
    {
        rows.Add(Row(list, task, depth, byParent));
        if (depth > 8)
        {
            return;
        }

        foreach (var child in byParent[task.Id].Where(t => includeDone || !t.IsCompleted).OrderBy(t => t.IsCompleted).ThenBy(t => t.SortOrder).ThenBy(t => t.CreatedAt))
        {
            Add(list, rows, child, byParent, depth + 1, includeDone);
        }
    }

    private static TaskRow Row(DoList list, TaskItem task, int depth, ILookup<string, TaskItem> byParent)
    {
        var children = byParent[task.Id].ToList();
        var labels = task.Labels.Select(list.Label).OfType<TaskLabel>().ToList();
        return new TaskRow(task, list.ProjectOf(task), labels, depth, children.Count(c => !c.IsCompleted), children.Count, children.Count(c => c.IsCompleted));
    }
}
