using System.Globalization;
using MatCloud.Contract;
using MatCloud.Core.Business;
using MatCloud.Core.Data;
using MatDo.Domain.Records;
using MatDo.Domain.Parsing;
using MatDo.Domain.Texts;

namespace MatCloud.Apps.Do.Business;

/// <summary>Where the quick add stands (ThixDo's <c>QuickAddDefaults</c>): defaults, not choices – what the text says wins.</summary>
public sealed record QuickAddDefaults(string? ProjectId = null, string? SectionId = null, DateOnly? DueDate = null, string? LabelId = null, string? ParentId = null);

/// <summary>What the quick add reads from a text (the chips under the field and the marks in it).</summary>
public sealed record QuickAddPreview(string Title, IReadOnlyList<QuickAddChip> Chips, IReadOnlyList<ParsedToken> Tokens);

public sealed record QuickAddChip(string Kind, string Icon, string Text);

/// <summary>The fields of a task the task page edits (the base of a merge: what the page showed).</summary>
public sealed record TaskFields(string Content, string? Description, int Priority, DateOnly? DueDate, TimeOnly? DueTime, string? Recurrence,
    DateOnly? DeadlineDate, IReadOnlyList<string> Labels, string ProjectId, string? SectionId)
{
    public static TaskFields Of(TaskItem task) => new(task.Content, task.Description, task.Priority, task.DueDate, task.DueTime, task.Recurrence,
        task.DeadlineDate, task.Labels, task.ProjectId, task.SectionId);
}

/// <summary>The fields of a project its form edits.</summary>
public sealed record ProjectFields(string Name, string Color, bool IsFavorite, bool IsArchived, string View)
{
    public static ProjectFields Of(TaskProject project) => new(project.Name, project.Color, project.IsFavorite, project.IsArchived, ProjectViews.Of(project.View));
}

/// <summary>The fields of a label its form edits.</summary>
public sealed record LabelFields(string Name, string Color, bool IsFavorite)
{
    public static LabelFields Of(TaskLabel label) => new(label.Name, label.Color, label.IsFavorite);
}

/// <summary>A saved record: its id, and whether another device had changed it since the page opened (its change and the page's are both in it now).</summary>
public sealed record Saved(string Id, bool Merged = false);

/// <summary>The day and the moment of the person (the server's zone, as every page of MatCloud): the dates of tasks are floating.</summary>
public static class DoClock
{
    public static DateTimeOffset Now => TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, MatCloud.Core.Web.Dates.Zone);

    public static DateOnly Today => DateOnly.FromDateTime(Now.DateTime);
}

/// <summary>
/// The tasks of MatDo in MatCloud – the business layer of the pages. MatDo's apps (ThixDo on Windows and macOS, MatDo for iPhone) keep the account's cloud
/// list in the general sync (app <c>do</c>, ThixDo docs/FORMAT.md › ThixCloud); these functions read and write the same items, so every device sees a
/// change of the browser with its next round. Every change runs under the lock of the account's stream (<see cref="SyncService.ChangeAsync"/>) and is
/// made from the records as they are then: a task page that was open while a device changed the task merges per field (what the page changed wins,
/// every other field is the device's – ThixDo docs/CONCEPT.md › Conflicts), a check-off counts from the current state. The rules are ThixDo's own code
/// (<see cref="TaskRules"/>, <see cref="QuickAddParser"/>: the package MatDo.Domain). Every function checks the actor first: the browser of the account
/// (no device: MatDo's devices use the general sync), and the app switched on.
/// </summary>
public static class DoBook
{
    public const string App = CloudApps.Do;

    public const int MaxContentLength = 500;
    public const int MaxDescriptionLength = 10_000;
    public const int MaxNameLength = 60;
    public const int MaxCommentLength = 10_000;

    /// <summary>At most this many ids in the order of a column of the board.</summary>
    public const int MaxOrder = 2000;

    private const string ReadOnlyText = "Das hat eine neuere Version von MatDo geschrieben – hier kann es nur gelesen werden.";

    // ---- reading ----

    public static async Task<DoList> LoadAsync(AppDbContext db, Actor actor, CancellationToken ct = default)
    {
        await RequireAsync(db, actor, ct);
        return await ReadAsync(db, actor, ct);
    }

    /// <summary>The long poll of the live pages: the latest revision as soon as a device or another browser changed something.</summary>
    public static async Task<long> WaitAsync(AppDbContext db, Actor actor, long since, TimeSpan timeout, CancellationToken ct)
    {
        await RequireAsync(db, actor, ct);
        return await SyncService.WaitAsync(db, actor, App, since, timeout, ct);
    }

    /// <summary>What the parser reads from a text with the projects, labels, sections and keywords of the list.</summary>
    public static async Task<QuickAddPreview> PreviewAsync(AppDbContext db, Actor actor, string? text, DateOnly today, TimeOnly now, CancellationToken ct = default)
    {
        var list = await LoadAsync(db, actor, ct);
        return Preview(list, text ?? string.Empty, today, now);
    }

    public static QuickAddPreview Preview(DoList list, string text, DateOnly today, TimeOnly now)
    {
        var parse = Languages.In("de", () => QuickAddParser.Parse(text, Context(list, today, now)));
        var chips = new List<QuickAddChip>();
        if (parse.DueDate is { } due)
        {
            chips.Add(new("date", parse.Recurrence is null ? "calendar" : "repeat",
                DoText.Due(due, parse.DueTime, today) + (parse.Recurrence is null ? string.Empty : " · " + (parse.RecurrenceText ?? DoText.Repeat(parse.Recurrence)))));
        }

        if (parse.Project is { } project)
        {
            chips.Add(new("project", "hash", ResolveProject(list, project) is { } found ? DoList.NameOf(found) : project));
        }

        if (parse.Section is { } section)
        {
            chips.Add(new("section", "list", section));
        }

        chips.AddRange(parse.Labels.Select(label => new QuickAddChip("label", "tag", list.LabelNamed(label)?.Name ?? label)));
        if (parse.Priority is { } priority and < 4)
        {
            chips.Add(new("priority", "flag", DoText.Priority(priority)));
        }

        if (parse.Deadline is { } deadline)
        {
            chips.Add(new("deadline", "target", "Frist " + DoText.Relative(deadline, today)));
        }

        if (!string.IsNullOrWhiteSpace(parse.Description))
        {
            chips.Add(new("description", "align-left", parse.Description));
        }

        return new QuickAddPreview(parse.Title, chips, parse.Tokens);
    }

    // ---- tasks ----

    /// <summary>
    /// The quick add (ThixDo's <c>QuickAddService.AddAsync</c> of a folder or cloud list): the parser reads the text; the project is what the text says, else
    /// where the page stands, else the inbox; a sub-task goes with its parent; labels that do not exist yet are made.
    /// </summary>
    public static async Task<Outcome<string>> QuickAddAsync(AppDbContext db, Actor actor, string? text, QuickAddDefaults? defaults, DateOnly today,
        DateTimeOffset now, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return Outcome<string>.Fail("Schreib, was zu tun ist.", "Text");
        }

        return await ChangeAsync(db, actor, now, ct, (list, writer) =>
        {
            var parse = Languages.In("de", () => QuickAddParser.Parse(text, Context(list, today, TimeOnly.FromDateTime(now.DateTime))));
            if (string.IsNullOrWhiteSpace(parse.Title))
            {
                return Outcome<string>.Fail("Die Aufgabe braucht einen Namen – im Text steht nur, wann oder wo.", "Text");
            }

            var parent = list.Task(defaults?.ParentId);
            var project = parent is not null ? list.ProjectOf(parent) : null;
            project ??= ResolveProject(list, parse.Project) ?? list.Project(defaults?.ProjectId) ?? list.Inbox;
            if (project.IsArchived)
            {
                project = list.Inbox;
            }

            string? sectionId = parent?.SectionId;
            if (parent is null && parse.Section is { } sectionName)
            {
                sectionId = project.Sections.FirstOrDefault(s => s.Name.Equals(sectionName, StringComparison.CurrentCultureIgnoreCase))?.Id;
            }
            else if (parent is null && defaults?.SectionId is { } defaultSection && project.Sections.Any(s => s.Id == defaultSection))
            {
                sectionId = defaultSection;
            }

            var labels = new List<string>();
            var made = new List<TaskLabel>();
            foreach (var name in parse.Labels)
            {
                var label = list.LabelNamed(name) ?? made.FirstOrDefault(l => l.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase));
                if (label is null)
                {
                    var clean = name.Trim().TrimStart('@');
                    if (clean.Length == 0 || clean.Length > MaxNameLength)
                    {
                        continue;
                    }

                    label = writer.Put(new TaskLabel
                    {
                        Id = NewId(),
                        Name = clean,
                        Color = "#808080",
                        SortOrder = list.Labels.Concat(made).Select(l => l.SortOrder + 1).DefaultIfEmpty(0).Max(),
                    });
                    made.Add(label);
                }

                if (!labels.Contains(label.Id))
                {
                    labels.Add(label.Id);
                }
            }

            if (list.Label(defaults?.LabelId) is { } defaultLabel && !labels.Contains(defaultLabel.Id))
            {
                labels.Add(defaultLabel.Id);
            }

            var task = new TaskItem
            {
                Id = NewId(),
                CreatedAt = writer.Now,
                ProjectId = project.Id,
                SectionId = sectionId,
                ParentId = parent?.Id,
                Content = parse.Title.Length > MaxContentLength ? parse.Title[..MaxContentLength] : parse.Title,
                Description = parse.Description,
                Priority = parse.Priority ?? 4,
                DueDate = parse.DueDate ?? defaults?.DueDate,
                DueTime = parse.DueTime,
                Recurrence = parse.Recurrence,
                RecurrenceText = parse.RecurrenceText,
                DeadlineDate = parse.Deadline,
                Labels = labels,
                SortOrder = NextSortOrder(list, project.Id),
                Source = TaskSources.App,
            };
            if (task.Recurrence is not null && task.DueDate is null)
            {
                task = task with { DueDate = Recurrence.FirstOnOrAfter(task.Recurrence, today) };
            }

            writer.EnsureInbox(project);
            return Outcome<string>.Success(writer.Put(task).Id);
        });
    }

    /// <summary>
    /// Saves the task page: <paramref name="mine"/> are the fields as the person left them, <paramref name="shown"/> the fields the page showed. Merged per
    /// field with the task as it is now: a field the person changed wins, every other field keeps what a device may have written meanwhile. A task moved to
    /// another project takes its sub-tasks along (as ThixDo's <c>MoveToProjectAsync</c>).
    /// </summary>
    public static Task<Outcome<Saved>> SaveTaskAsync(AppDbContext db, Actor actor, string? id, TaskFields mine, TaskFields shown, long shownRevision,
        DateTimeOffset now, CancellationToken ct = default)
        => ChangeAsync(db, actor, now, ct, (list, writer) =>
        {
            if (list.Task(id) is not { } current)
            {
                return Outcome<Saved>.Fail("Die Aufgabe gibt es nicht mehr – sie wurde auf einem anderen Gerät gelöscht.");
            }

            if (DoList.IsReadOnly(current))
            {
                return Outcome<Saved>.Fail(ReadOnlyText);
            }

            var there = TaskFields.Of(current);
            var merged = new TaskFields(
                Pick(shown.Content, mine.Content.Trim(), there.Content),
                Pick(Blank(shown.Description), Blank(mine.Description), there.Description),
                Pick(shown.Priority, mine.Priority, there.Priority),
                Pick(shown.DueDate, mine.DueDate, there.DueDate),
                Pick(shown.DueTime, mine.DueTime, there.DueTime),
                Pick(Blank(shown.Recurrence), Blank(mine.Recurrence), there.Recurrence),
                Pick(shown.DeadlineDate, mine.DeadlineDate, there.DeadlineDate),
                SameSet(shown.Labels, mine.Labels) ? there.Labels : mine.Labels,
                Pick(shown.ProjectId, mine.ProjectId, there.ProjectId),
                Pick(Blank(shown.SectionId), Blank(mine.SectionId), there.SectionId));

            var changed = current with
            {
                Content = merged.Content,
                Description = merged.Description,
                Priority = merged.Priority,
                DueDate = merged.DueDate,
                DueTime = merged.DueTime,
                Recurrence = merged.Recurrence,
                RecurrenceText = merged.Recurrence == current.Recurrence ? current.RecurrenceText : null,
                DeadlineDate = merged.DeadlineDate,
                Labels = [.. merged.Labels.Where(l => list.Label(l) is not null).Distinct(StringComparer.Ordinal)],
                ProjectId = merged.ProjectId,
                SectionId = merged.SectionId,
            };
            if (Check(list, changed) is { } problem)
            {
                return Outcome<Saved>.Fail(problem.Message, problem.Field);
            }

            changed = Clean(list, changed);
            var target = list.ProjectOf(changed);
            if (target.Id != list.ProjectOf(current).Id)
            {
                // a task into another project: without its parent (unless it is in the same project), its sub-tasks along
                changed = changed with { ParentId = list.Task(changed.ParentId) is { } parent && list.ProjectOf(parent).Id == target.Id ? changed.ParentId : null };
                foreach (var child in TaskRules.DescendantsOf(current.Id, list.Tasks).Where(t => !DoList.IsReadOnly(t)))
                {
                    writer.Put(child with { ProjectId = target.Id, SectionId = null });
                }

                writer.EnsureInbox(target);
            }

            if (changed == current)
            {
                return Outcome<Saved>.Success(new Saved(current.Id));
            }

            writer.Put(changed);
            return Outcome<Saved>.Success(new Saved(current.Id, current.Revision != shownRevision));
        });

    /// <summary>Checks a task off (ThixDo's <see cref="TaskRules.Complete"/>): a repeating one moves to its next date, sub-tasks go along.</summary>
    public static Task<Outcome<string>> CompleteAsync(AppDbContext db, Actor actor, string? id, string by, DateOnly today, DateTimeOffset now, CancellationToken ct = default)
        => ChangeAsync(db, actor, now, ct, (list, writer) =>
        {
            if (Writable(list.Task(id)) is { Ok: false } bad)
            {
                return bad;
            }

            var task = list.Task(id)!;
            foreach (var changed in TaskRules.Complete(task, list.Tasks, today, writer.Now, by))
            {
                writer.Put(changed);
            }

            return Outcome<string>.Success(task.Id);
        });

    /// <summary>Takes the newest check-off back (ThixDo's <see cref="TaskRules.Reopen"/>).</summary>
    public static Task<Outcome<string>> ReopenAsync(AppDbContext db, Actor actor, string? id, DateTimeOffset now, CancellationToken ct = default)
        => ChangeAsync(db, actor, now, ct, (list, writer) =>
        {
            if (Writable(list.Task(id)) is { Ok: false } bad)
            {
                return bad;
            }

            if (TaskRules.Reopen(list.Task(id)!) is { } reopened)
            {
                writer.Put(reopened);
            }

            return Outcome<string>.Success(id!);
        });

    /// <summary>Deletes a task with its sub-tasks (tombstones: the devices delete them too).</summary>
    public static Task<Outcome<string>> DeleteTaskAsync(AppDbContext db, Actor actor, string? id, DateTimeOffset now, CancellationToken ct = default)
        => ChangeAsync(db, actor, now, ct, (list, writer) =>
        {
            if (Writable(list.Task(id)) is { Ok: false } bad)
            {
                return bad;
            }

            var task = list.Task(id)!;
            writer.Delete(DoList.TaskCollection, task.Id);
            foreach (var child in TaskRules.DescendantsOf(task.Id, list.Tasks))
            {
                writer.Delete(DoList.TaskCollection, child.Id);
            }

            return Outcome<string>.Success(task.ParentId ?? string.Empty);
        });

    /// <summary>
    /// Another date (null: none, also no time and no repetition); a repeating task keeps its rule from the new date (ThixDo's <c>SetDueAsync</c>). With
    /// <paramref name="exact"/> (a task dropped on a day of the calendar) the task gets exactly that day and keeps its time and rule: a repeating task moves
    /// only this date (MatDo's <c>SetDueAsync</c>, ThixDo CONCEPT.md › Calendar).
    /// </summary>
    public static Task<Outcome<string>> SetDueAsync(AppDbContext db, Actor actor, string? id, DateOnly? due, DateTimeOffset now, CancellationToken ct = default,
        bool exact = false)
        => ChangeAsync(db, actor, now, ct, (list, writer) =>
        {
            if (Writable(list.Task(id)) is { Ok: false } bad)
            {
                return bad;
            }

            var task = list.Task(id)!;
            var changed = exact && due is not null ? task with { DueDate = due } : WithDue(task, due);
            if (changed != task)
            {
                writer.Put(changed);
            }

            return Outcome<string>.Success(id!);
        });

    /// <summary>
    /// A card of the board put down (ThixDo CONCEPT.md › Board): into a section of its project (null: none) with its sub-tasks – a sub-task moved on its
    /// own leaves its parent –, then the order of that column (<paramref name="order"/>: the ids of its cards, top first; others are left alone).
    /// </summary>
    public static Task<Outcome<string>> MoveTaskAsync(AppDbContext db, Actor actor, string? id, string? sectionId, IReadOnlyList<string>? order, DateTimeOffset now,
        CancellationToken ct = default)
        => ChangeAsync(db, actor, now, ct, (list, writer) =>
        {
            if (Writable(list.Task(id)) is { Ok: false } bad)
            {
                return bad;
            }

            if (order is { Count: > MaxOrder })
            {
                return Outcome<string>.Fail("Zu viele Aufgaben auf einmal.");
            }

            var task = list.Task(id)!;
            var project = list.ProjectOf(task);
            sectionId = Blank(sectionId);
            if (sectionId is not null && project.Sections.All(s => s.Id != sectionId))
            {
                return Outcome<string>.Fail("Den Abschnitt gibt es nicht mehr – er wurde auf einem anderen Gerät gelöscht.");
            }

            var changes = new Dictionary<string, TaskItem>(StringComparer.Ordinal);
            TaskItem Current(TaskItem t) => changes.GetValueOrDefault(t.Id) ?? t;
            if (task.SectionId != sectionId || task.ParentId is not null)
            {
                changes[task.Id] = task with { SectionId = sectionId, ParentId = null };
                foreach (var child in TaskRules.DescendantsOf(task.Id, list.Tasks).Where(t => !DoList.IsReadOnly(t) && t.SectionId != sectionId))
                {
                    changes[child.Id] = child with { SectionId = sectionId };
                }
            }

            var position = 0;
            foreach (var other in (order ?? []).Select(list.Task).OfType<TaskItem>().Distinct())
            {
                var at = Current(other);
                if (DoList.IsReadOnly(at) || at.IsCompleted || list.ProjectOf(at).Id != project.Id || at.SectionId != sectionId || at.ParentId is not null)
                {
                    continue;
                }

                if (at.SortOrder != position)
                {
                    changes[at.Id] = at with { SortOrder = position };
                }

                position++;
            }

            foreach (var changed in changes.Values)
            {
                writer.Put(changed);
            }

            return Outcome<string>.Success(task.Id);
        });

    /// <summary>
    /// The view of a project (list, board, calendar): the project's own, so every device and member sees it (ThixDo CONCEPT.md); the inbox has one too.
    /// A view this MatCloud does not know stays while the person keeps the list.
    /// </summary>
    public static Task<Outcome<string>> SetViewAsync(AppDbContext db, Actor actor, string? id, string? view, DateTimeOffset now, CancellationToken ct = default)
        => ChangeAsync(db, actor, now, ct, (list, writer) =>
        {
            if (list.Project(id) is not { } project)
            {
                return Outcome<string>.Missing();
            }

            if (DoList.IsReadOnly(project))
            {
                return Outcome<string>.Fail(ReadOnlyText);
            }

            if (!ProjectViews.IsKnown(view))
            {
                return Outcome<string>.Fail("Diese Ansicht gibt es nicht.");
            }

            if (ProjectViews.Of(project.View) != view)
            {
                writer.Put(project with { View = view! });
                writer.EnsureInbox(project);
            }

            return Outcome<string>.Success(project.Id);
        });

    /// <summary>Every overdue task onto today.</summary>
    public static Task<Outcome<int>> RescheduleOverdueAsync(AppDbContext db, Actor actor, DateOnly today, DateTimeOffset now, CancellationToken ct = default)
        => ChangeAsync(db, actor, now, ct, (list, writer) =>
        {
            var overdue = list.Tasks.Where(t => !t.IsCompleted && t.DueDate < today && !DoList.IsReadOnly(t)).ToList();
            foreach (var task in overdue)
            {
                writer.Put(WithDue(task, today));
            }

            return Outcome<int>.Success(overdue.Count);
        });

    public static Task<Outcome<string>> AddCommentAsync(AppDbContext db, Actor actor, string? id, string? text, string author, DateTimeOffset now, CancellationToken ct = default)
        => ChangeAsync(db, actor, now, ct, (list, writer) =>
        {
            var clean = text?.Trim() ?? string.Empty;
            if (clean.Length == 0)
            {
                return Outcome<string>.Fail("Schreib einen Kommentar.", "Comment");
            }

            if (clean.Length > MaxCommentLength)
            {
                return Outcome<string>.Fail($"Der Kommentar ist zu lang (höchstens {MaxCommentLength} Zeichen).", "Comment");
            }

            if (Writable(list.Task(id)) is { Ok: false } bad)
            {
                return bad;
            }

            var task = list.Task(id)!;
            var comment = new TaskComment { Id = NewId(), Author = author.Length > 0 ? author : "MatCloud", Text = clean, CreatedAt = writer.Now };
            writer.Put(task with { Comments = [.. task.Comments, comment] });
            return Outcome<string>.Success(comment.Id);
        });

    public static Task<Outcome<string>> DeleteCommentAsync(AppDbContext db, Actor actor, string? id, string? commentId, DateTimeOffset now, CancellationToken ct = default)
        => ChangeAsync(db, actor, now, ct, (list, writer) =>
        {
            if (Writable(list.Task(id)) is { Ok: false } bad)
            {
                return bad;
            }

            var task = list.Task(id)!;
            if (task.Comments.All(c => c.Id != commentId))
            {
                return Outcome<string>.Success(task.Id);
            }

            writer.Put(task with { Comments = [.. task.Comments.Where(c => c.Id != commentId)] });
            return Outcome<string>.Success(task.Id);
        });

    // ---- projects ----

    /// <summary>A new project (<paramref name="id"/> null) or the project form saved, merged per field like a task.</summary>
    public static Task<Outcome<Saved>> SaveProjectAsync(AppDbContext db, Actor actor, string? id, ProjectFields mine, ProjectFields? shown, long shownRevision,
        DateTimeOffset now, CancellationToken ct = default)
        => ChangeAsync(db, actor, now, ct, (list, writer) =>
        {
            var current = id is null ? null : list.Project(id);
            if (id is not null && current is null)
            {
                return Outcome<Saved>.Fail("Das Projekt gibt es nicht mehr – es wurde auf einem anderen Gerät gelöscht.");
            }

            if (current is not null && DoList.IsReadOnly(current))
            {
                return Outcome<Saved>.Fail(ReadOnlyText);
            }

            var basis = current is null ? null : ProjectFields.Of(current);
            var fields = basis is null || shown is null
                ? mine
                : new ProjectFields(
                    Pick(shown.Name, mine.Name, basis.Name),
                    Pick(shown.Color, mine.Color, basis.Color),
                    Pick(shown.IsFavorite, mine.IsFavorite, basis.IsFavorite),
                    Pick(shown.IsArchived, mine.IsArchived, basis.IsArchived),
                    Pick(shown.View, mine.View, basis.View));
            var name = fields.Name.Trim();
            var isInbox = current?.IsInbox == true;
            if (!isInbox)
            {
                if (name.Length == 0)
                {
                    return Outcome<Saved>.Fail("Gib dem Projekt einen Namen.", "Name");
                }

                if (name.Length > MaxNameLength)
                {
                    return Outcome<Saved>.Fail($"Der Name ist zu lang (höchstens {MaxNameLength} Zeichen).", "Name");
                }

                if (name.Equals(DoList.InboxName, StringComparison.CurrentCultureIgnoreCase) || name.Equals("Inbox", StringComparison.OrdinalIgnoreCase))
                {
                    return Outcome<Saved>.Fail("„Eingang“ heißt schon der Eingang der Liste.", "Name");
                }

                if (list.StoredProjects.Any(p => p.Id != id && !p.IsInbox && p.TeamId is null && p.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase)))
                {
                    return Outcome<Saved>.Fail($"Ein Projekt „{name}“ gibt es schon.", "Name");
                }
            }

            if (!Palette.IsColor(fields.Color))
            {
                return Outcome<Saved>.Fail("Wähle eine Farbe.", "Color");
            }

            if (isInbox && fields.IsArchived)
            {
                return Outcome<Saved>.Fail("Den Eingang kann man nicht archivieren.", "IsArchived");
            }

            if (!ProjectViews.IsKnown(fields.View))
            {
                return Outcome<Saved>.Fail("Diese Ansicht gibt es nicht.", "View");
            }

            var project = (current ?? new TaskProject { Id = NewId(), SortOrder = list.StoredProjects.Select(p => p.SortOrder + 1).DefaultIfEmpty(0).Max() }) with
            {
                Name = isInbox ? current!.Name : name,
                Color = fields.Color,
                IsFavorite = fields.IsFavorite,
                IsArchived = !isInbox && fields.IsArchived,
                // a view this MatCloud does not know stays as it came while the person keeps "Liste"
                View = current is not null && fields.View == ProjectViews.Of(current.View) ? current.View : fields.View,
            };
            if (project == current)
            {
                return Outcome<Saved>.Success(new Saved(project.Id));
            }

            writer.Put(project);
            return Outcome<Saved>.Success(new Saved(project.Id, current is not null && current.Revision != shownRevision));
        });

    /// <summary>Deletes a project with its tasks (tombstones); the inbox stays.</summary>
    public static Task<Outcome<string>> DeleteProjectAsync(AppDbContext db, Actor actor, string? id, DateTimeOffset now, CancellationToken ct = default)
        => ChangeAsync(db, actor, now, ct, (list, writer) =>
        {
            if (list.Project(id) is not { } project)
            {
                return Outcome<string>.Missing();
            }

            if (project.IsInbox)
            {
                return Outcome<string>.Fail("Den Eingang kann man nicht löschen.");
            }

            if (DoList.IsReadOnly(project))
            {
                return Outcome<string>.Fail(ReadOnlyText);
            }

            writer.Delete(DoList.ProjectCollection, project.Id);
            foreach (var task in list.Tasks.Where(t => t.ProjectId == project.Id))
            {
                writer.Delete(DoList.TaskCollection, task.Id);
            }

            return Outcome<string>.Success(project.Id);
        });

    public static Task<Outcome<string>> AddSectionAsync(AppDbContext db, Actor actor, string? projectId, string? name, DateTimeOffset now, CancellationToken ct = default)
        => ChangeProjectAsync(db, actor, projectId, now, ct, (list, project) =>
        {
            if (CheckSectionName(project, name, null) is { } problem)
            {
                return (null, problem);
            }

            var section = new ProjectSection { Id = NewId(), Name = name!.Trim(), SortOrder = project.Sections.Select(s => s.SortOrder + 1).DefaultIfEmpty(0).Max() };
            return (project with { Sections = [.. project.Sections, section] }, null);
        });

    public static Task<Outcome<string>> RenameSectionAsync(AppDbContext db, Actor actor, string? projectId, string? sectionId, string? name, DateTimeOffset now, CancellationToken ct = default)
        => ChangeProjectAsync(db, actor, projectId, now, ct, (list, project) =>
        {
            if (project.Sections.All(s => s.Id != sectionId))
            {
                return (null, ("Den Abschnitt gibt es nicht mehr.", "Section"));
            }

            if (CheckSectionName(project, name, sectionId) is { } problem)
            {
                return (null, problem);
            }

            return (project with { Sections = [.. project.Sections.Select(s => s.Id == sectionId ? s with { Name = name!.Trim() } : s)] }, null);
        });

    /// <summary>Moves a section one place up (-1) or down (+1).</summary>
    public static Task<Outcome<string>> MoveSectionAsync(AppDbContext db, Actor actor, string? projectId, string? sectionId, int step, DateTimeOffset now, CancellationToken ct = default)
        => ChangeProjectAsync(db, actor, projectId, now, ct, (list, project) =>
        {
            var sections = project.Sections.OrderBy(s => s.SortOrder).ToList();
            var index = sections.FindIndex(s => s.Id == sectionId);
            var target = index + Math.Sign(step);
            if (index < 0 || target < 0 || target >= sections.Count)
            {
                return (null, null);
            }

            (sections[index], sections[target]) = (sections[target], sections[index]);
            return (project with { Sections = [.. sections.Select((s, position) => s with { SortOrder = position })] }, null);
        });

    /// <summary>Removes a section; its tasks stay in the project without a section.</summary>
    public static Task<Outcome<string>> DeleteSectionAsync(AppDbContext db, Actor actor, string? projectId, string? sectionId, DateTimeOffset now, CancellationToken ct = default)
        => ChangeAsync(db, actor, now, ct, (list, writer) =>
        {
            if (list.Project(projectId) is not { } project)
            {
                return Outcome<string>.Missing();
            }

            if (DoList.IsReadOnly(project))
            {
                return Outcome<string>.Fail(ReadOnlyText);
            }

            if (project.Sections.Any(s => s.Id == sectionId))
            {
                writer.Put(project with { Sections = [.. project.Sections.Where(s => s.Id != sectionId)] });
                foreach (var task in list.Tasks.Where(t => t.SectionId == sectionId && !DoList.IsReadOnly(t)))
                {
                    writer.Put(task with { SectionId = null });
                }
            }

            return Outcome<string>.Success(project.Id);
        });

    // ---- labels ----

    public static Task<Outcome<Saved>> SaveLabelAsync(AppDbContext db, Actor actor, string? id, LabelFields mine, LabelFields? shown, long shownRevision,
        DateTimeOffset now, CancellationToken ct = default)
        => ChangeAsync(db, actor, now, ct, (list, writer) =>
        {
            var current = id is null ? null : list.Label(id);
            if (id is not null && current is null)
            {
                return Outcome<Saved>.Fail("Das Label gibt es nicht mehr – es wurde auf einem anderen Gerät gelöscht.");
            }

            if (current is not null && DoList.IsReadOnly(current))
            {
                return Outcome<Saved>.Fail(ReadOnlyText);
            }

            var basis = current is null ? null : LabelFields.Of(current);
            var fields = basis is null || shown is null
                ? mine
                : new LabelFields(Pick(shown.Name, mine.Name, basis.Name), Pick(shown.Color, mine.Color, basis.Color), Pick(shown.IsFavorite, mine.IsFavorite, basis.IsFavorite));
            var name = fields.Name.Trim().TrimStart('@');
            if (name.Length == 0)
            {
                return Outcome<Saved>.Fail("Gib dem Label einen Namen.", "Name");
            }

            if (name.Length > MaxNameLength)
            {
                return Outcome<Saved>.Fail($"Der Name ist zu lang (höchstens {MaxNameLength} Zeichen).", "Name");
            }

            if (name.Any(char.IsWhiteSpace))
            {
                return Outcome<Saved>.Fail("Ein Label ist ein Wort (ohne Leerzeichen) – so findet die Schnelleingabe es mit @.", "Name");
            }

            if (list.Labels.Any(l => l.Id != id && l.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase)))
            {
                return Outcome<Saved>.Fail($"Ein Label „{name}“ gibt es schon.", "Name");
            }

            if (!Palette.IsColor(fields.Color))
            {
                return Outcome<Saved>.Fail("Wähle eine Farbe.", "Color");
            }

            var label = (current ?? new TaskLabel { Id = NewId(), SortOrder = list.Labels.Select(l => l.SortOrder + 1).DefaultIfEmpty(0).Max() }) with
            {
                Name = name,
                Color = fields.Color,
                IsFavorite = fields.IsFavorite,
            };
            if (label == current)
            {
                return Outcome<Saved>.Success(new Saved(label.Id));
            }

            writer.Put(label);
            return Outcome<Saved>.Success(new Saved(label.Id, current is not null && current.Revision != shownRevision));
        });

    /// <summary>Deletes a label; the tasks lose it.</summary>
    public static Task<Outcome<string>> DeleteLabelAsync(AppDbContext db, Actor actor, string? id, DateTimeOffset now, CancellationToken ct = default)
        => ChangeAsync(db, actor, now, ct, (list, writer) =>
        {
            if (list.Label(id) is not { } label)
            {
                return Outcome<string>.Missing();
            }

            if (DoList.IsReadOnly(label))
            {
                return Outcome<string>.Fail(ReadOnlyText);
            }

            writer.Delete(DoList.LabelCollection, label.Id);
            foreach (var task in list.Tasks.Where(t => t.Labels.Contains(label.Id) && !DoList.IsReadOnly(t)))
            {
                writer.Put(task with { Labels = [.. task.Labels.Where(l => l != label.Id)] });
            }

            return Outcome<string>.Success(label.Id);
        });

    // ---- helpers ----

    internal static async Task RequireAsync(AppDbContext db, Actor actor, CancellationToken ct)
    {
        if (actor.DeviceId is not null)
        {
            throw new NotAllowedException("Die Seiten von MatDo sind für den Browser; MatDo-Geräte nutzen die allgemeine Synchronisierung.");
        }

        if (!await AppService.IsEnabledAsync(db, App, ct))
        {
            throw new NotAllowedException(AppService.SwitchedOffText(App));
        }
    }

    private static async Task<DoList> ReadAsync(AppDbContext db, Actor actor, CancellationToken ct)
    {
        var items = new List<SyncItemDto>();
        foreach (var collection in new[] { DoList.SettingsCollection, DoList.ProjectCollection, DoList.LabelCollection, DoList.TaskCollection })
        {
            items.AddRange(await SyncService.ItemsAsync(db, actor, App, collection, ct));
        }

        return DoList.From(items, await SyncService.LatestAsync(db, actor.UserId, App, ct));
    }

    /// <summary>A change made from the list as it is under the lock of the stream; what the writer collected is stored when the outcome is good.</summary>
    private static async Task<Outcome<T>> ChangeAsync<T>(AppDbContext db, Actor actor, DateTimeOffset now, CancellationToken ct, Func<DoList, Writer, Outcome<T>> change)
    {
        await RequireAsync(db, actor, ct);
        Outcome<T> outcome = Outcome<T>.Missing();
        await SyncService.ChangeAsync(db, actor, App, async () =>
        {
            var list = await ReadAsync(db, actor, ct);
            var writer = new Writer(list, now);
            outcome = change(list, writer);
            return outcome.Ok ? writer.Items : [];
        }, ct);
        return outcome;
    }

    /// <summary>A change of one project's record (its sections): the change returns the new project (null: nothing to do) or a problem.</summary>
    private static Task<Outcome<string>> ChangeProjectAsync(AppDbContext db, Actor actor, string? projectId, DateTimeOffset now, CancellationToken ct,
        Func<DoList, TaskProject, (TaskProject? Project, (string Message, string Field)? Problem)> change)
        => ChangeAsync(db, actor, now, ct, (list, writer) =>
        {
            if (list.Project(projectId) is not { } project)
            {
                return Outcome<string>.Missing();
            }

            if (DoList.IsReadOnly(project))
            {
                return Outcome<string>.Fail(ReadOnlyText);
            }

            var (changed, problem) = change(list, project);
            if (problem is { } p)
            {
                return Outcome<string>.Fail(p.Message, p.Field);
            }

            if (changed is not null && changed != project)
            {
                writer.Put(changed);
            }

            return Outcome<string>.Success(project.Id);
        });

    private static Outcome<string> Writable(TaskItem? task)
        => task is null ? Outcome<string>.Missing() : DoList.IsReadOnly(task) ? Outcome<string>.Fail(ReadOnlyText) : Outcome<string>.Success(task.Id);

    private static TaskItem WithDue(TaskItem task, DateOnly? due)
        => due is null
            ? task with { DueDate = null, DueTime = null, Recurrence = null, RecurrenceText = null }
            : task with { DueDate = task.IsRepeating ? Recurrence.FirstOnOrAfter(task.Recurrence!, due.Value) : due };

    /// <summary>What the parser knows about the list (ThixDo's <c>QuickAddService.Context</c>).</summary>
    private static ParseContext Context(DoList list, DateOnly today, TimeOnly now)
    {
        var projects = list.Targets;
        var sections = new Dictionary<string, IReadOnlyList<string>>();
        foreach (var project in projects)
        {
            var names = project.Sections.OrderBy(s => s.SortOrder).Select(s => s.Name).ToList();
            sections[project.Name.ToLower(CultureInfo.InvariantCulture)] = names;
            if (project.IsInbox)
            {
                sections[string.Empty] = names;
            }
        }

        return new ParseContext
        {
            Today = today,
            Now = now,
            Projects = [.. projects.Where(p => !p.IsInbox).Select(p => p.Name).Append(DoList.InboxName).Append("Inbox").Distinct(StringComparer.OrdinalIgnoreCase)],
            Labels = [.. list.Labels.Select(l => l.Name)],
            Sections = sections,
            Keywords = Enum.GetValues<KeywordKind>().ToDictionary(kind => kind, kind => list.Settings.WordsOf(kind)),
            AllowNewProjects = false,
            AllowNewLabels = true,
        };
    }

    private static TaskProject? ResolveProject(DoList list, string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        if (name.Equals(DoList.InboxName, StringComparison.OrdinalIgnoreCase) || name.Equals("Inbox", StringComparison.OrdinalIgnoreCase))
        {
            return list.Inbox;
        }

        return list.ActiveProjects.Where(p => p.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase))
            .OrderBy(p => p.TeamId is not null).ThenBy(p => p.Id, StringComparer.Ordinal).FirstOrDefault();
    }

    /// <summary>The rules of a task (ThixDo's <c>TaskService.Check</c>).</summary>
    private static (string Message, string Field)? Check(DoList list, TaskItem task)
    {
        var content = task.Content.Trim();
        if (content.Length == 0)
        {
            return ("Gib der Aufgabe einen Namen.", "Content");
        }

        if (content.Length > MaxContentLength)
        {
            return ($"Der Name ist zu lang (höchstens {MaxContentLength} Zeichen).", "Content");
        }

        if (task.Description?.Length > MaxDescriptionLength)
        {
            return ($"Die Beschreibung ist zu lang (höchstens {MaxDescriptionLength} Zeichen).", "Description");
        }

        if (task.Priority is < 1 or > 4)
        {
            return ("Die Priorität ist 1 bis 4.", "Priority");
        }

        if (task.Recurrence is { Length: > 0 } rule && !Recurrence.IsValid(rule))
        {
            return ("Diese Wiederholung kennt MatDo nicht.", "Recurrence");
        }

        if (task.IsRepeating && task.DueDate is null)
        {
            return ("Eine Aufgabe, die sich wiederholt, braucht ein Datum.", "DueDate");
        }

        if (task.DueTime is not null && task.DueDate is null)
        {
            return ("Eine Uhrzeit braucht ein Datum.", "DueTime");
        }

        if (list.Project(task.ProjectId) is null)
        {
            return ("Wähle ein Projekt.", "ProjectId");
        }

        return null;
    }

    /// <summary>A section that is not in the task's project is dropped; a parent that is gone, the task itself or one of its sub-tasks is no parent.</summary>
    private static TaskItem Clean(DoList list, TaskItem task)
    {
        var project = list.Project(task.ProjectId)!;
        if (task.SectionId is not null && project.Sections.All(s => s.Id != task.SectionId))
        {
            task = task with { SectionId = null };
        }

        if (task.ParentId is { } parentId
            && (list.Task(parentId) is null || parentId == task.Id || TaskRules.DescendantsOf(task.Id, list.Tasks).Any(t => t.Id == parentId)))
        {
            task = task with { ParentId = null };
        }

        return task with { Content = task.Content.Trim() };
    }

    private static (string Message, string Field)? CheckSectionName(TaskProject project, string? name, string? sectionId)
    {
        var trimmed = name?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            return ("Gib dem Abschnitt einen Namen.", "Section");
        }

        if (trimmed.Length > MaxNameLength)
        {
            return ($"Der Name ist zu lang (höchstens {MaxNameLength} Zeichen).", "Section");
        }

        return project.Sections.Any(s => s.Id != sectionId && s.Name.Equals(trimmed, StringComparison.CurrentCultureIgnoreCase))
            ? ($"Einen Abschnitt „{trimmed}“ gibt es schon.", "Section")
            : null;
    }

    private static int NextSortOrder(DoList list, string projectId)
        => list.Tasks.Where(t => t.ProjectId == projectId).Select(t => t.SortOrder + 1).DefaultIfEmpty(0).Max();

    private static string NewId() => Guid.NewGuid().ToString("D");

    /// <summary>The merge of one field (CONCEPT.md › Conflicts): what the page changed wins, else what is there now.</summary>
    private static T Pick<T>(T shown, T mine, T now) => EqualityComparer<T>.Default.Equals(shown, mine) ? now : mine;

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static bool SameSet(IReadOnlyList<string> a, IReadOnlyList<string> b) => a.ToHashSet(StringComparer.Ordinal).SetEquals(b);

    /// <summary>
    /// Collects the records of a change, each stamped: its revision raised, the time just after the item it replaces (or now), MatCloud as the writer.
    /// The same record twice: the later one counts.
    /// </summary>
    private sealed class Writer(DoList list, DateTimeOffset now)
    {
        private readonly Dictionary<string, SyncItemDto> _items = new(StringComparer.Ordinal);

        public DateTimeOffset Now { get; } = now;

        public IReadOnlyList<SyncItemDto> Items => [.. _items.Values];

        public TaskItem Put(TaskItem task)
        {
            var stamped = task with { Revision = task.Revision + 1, UpdatedAt = list.NextStamp(DoList.TaskCollection, task.Id, Now), UpdatedBy = DoList.WrittenBy };
            _items[DoList.TaskCollection + "/" + task.Id] = DoList.ItemOf(DoList.TaskCollection, stamped);
            return stamped;
        }

        public TaskProject Put(TaskProject project)
        {
            var stamped = project with { Revision = project.Revision + 1, UpdatedAt = list.NextStamp(DoList.ProjectCollection, project.Id, Now), UpdatedBy = DoList.WrittenBy };
            _items[DoList.ProjectCollection + "/" + project.Id] = DoList.ItemOf(DoList.ProjectCollection, stamped);
            return stamped;
        }

        public TaskLabel Put(TaskLabel label)
        {
            var stamped = label with { Revision = label.Revision + 1, UpdatedAt = list.NextStamp(DoList.LabelCollection, label.Id, Now), UpdatedBy = DoList.WrittenBy };
            _items[DoList.LabelCollection + "/" + label.Id] = DoList.ItemOf(DoList.LabelCollection, stamped);
            return stamped;
        }

        public void Delete(string collection, string id) => _items[collection + "/" + id] = DoList.Tombstone(collection, id, list.NextStamp(collection, id, Now));

        /// <summary>A task goes into the inbox of a new list: the inbox is written too, stamped 1970 (the inbox of any device wins over it).</summary>
        public void EnsureInbox(TaskProject project)
        {
            if (project.Id == list.Inbox.Id && !list.InboxIsStored && !_items.ContainsKey(DoList.ProjectCollection + "/" + project.Id))
            {
                _items[DoList.ProjectCollection + "/" + project.Id] = DoList.ItemOf(DoList.ProjectCollection, list.Inbox);
            }
        }
    }
}
