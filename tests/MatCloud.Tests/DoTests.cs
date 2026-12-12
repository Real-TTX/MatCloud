using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using MatCloud.Apps.Do.Business;
using MatCloud.Contract;
using MatCloud.Core.Business;
using MatCloud.Core.Data;
using MatCloud.Core.Web;
using Microsoft.AspNetCore.Mvc.Testing;
using ThixDo.Core.Files;
using ThixDo.Core.Models;

namespace MatCloud.Tests;

/// <summary>
/// MatDo in MatCloud (the module "do"): the copy of ThixDo's parser and rules, the views, and – against a real PostgreSQL (MATCLOUD_TEST_DB) – the
/// business layer on the items of the general sync as ThixDo and MatDo for iPhone write them (quick add, the merge per field, check-offs, projects,
/// sections, labels), the pages and the menu that shows only while the app is on.
/// </summary>
public sealed class DoTests
{
    private static readonly DateOnly Today = new(2026, 12, 12);
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 9, 30, 0, TimeSpan.FromHours(1));

    private static Actor Browser(User user) => new(user.Id, user.IsAdmin);

    private static Actor Device(User user) => new(user.Id, user.IsAdmin, 7, "ANNA-PC", CloudApps.Do);

    // ---- without a database ----

    [Fact]
    public void The_parser_records_and_rules_are_the_copy_of_ThixDo_that_thixdo_version_names()
    {
        var folder = Path.Combine(Root(), "src", "Apps", "MatCloud.Apps.Do", "ThixDo");
        var lines = File.ReadAllLines(Path.Combine(folder, "thixdo.version")).Skip(1).Where(l => l.Length > 0).ToList();
        Assert.Contains(lines, l => l.EndsWith("Parsing/QuickAddParser.cs", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.EndsWith("Business/TaskRules.cs", StringComparison.Ordinal));
        foreach (var line in lines)
        {
            var (hash, file) = (line[..64], line[66..]);
            var text = File.ReadAllText(Path.Combine(folder, file)).Replace("\r\n", "\n", StringComparison.Ordinal);
            Assert.True(hash == Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text))), $"ThixDo/{file} was edited here: copy it again from ThixDo (tools/thixdo-copy.js).");
        }
    }

    [Fact]
    public void A_list_is_read_from_the_items_and_a_record_keeps_the_fields_a_newer_client_wrote()
    {
        var task = """{"id":"t1","revision":4,"updatedAt":"2026-12-11T08:00:00+01:00","updatedBy":"ANNA-PC","projectId":"p1","content":"Rasen mähen","priority":2,"labels":["l1"],"futureField":{"x":1}}""";
        var list = DoList.From([
            Item(DoList.ProjectCollection, "p1", """{"id":"p1","name":"Haus","color":"#299438","sections":[{"id":"s1","name":"Garten","sortOrder":0}]}"""),
            Item(DoList.LabelCollection, "l1", """{"id":"l1","name":"draußen","color":"#eb8909"}"""),
            Item(DoList.TaskCollection, "t1", task),
            Item(DoList.TaskCollection, "other", """{"id":"not-the-key","content":"x"}"""),
            Item(DoList.TaskCollection, "broken", "{nope"),
        ], 9);

        Assert.Equal(["t1"], list.Tasks.Select(t => t.Id));
        Assert.Equal(DoList.InboxId, list.Inbox.Id);
        Assert.False(list.InboxIsStored);
        Assert.Equal("Haus", list.ProjectOf(list.Tasks[0]).Name);

        // written again: the unknown field is kept, the hash is ThixDo's (of the compact text)
        var item = DoList.ItemOf(DoList.TaskCollection, list.Tasks[0] with { Content = "Rasen mähen!" });
        var node = JsonNode.Parse(item.Data!)!;
        Assert.Equal(1, node["futureField"]!["x"]!.GetValue<int>());
        Assert.Equal("Rasen mähen!", node["content"]!.GetValue<string>());
        Assert.Contains("ä", item.Data);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(item.Data!))), item.ContentHash);
    }

    [Fact]
    public void The_views_are_MatDos()
    {
        var list = Sample();
        var (overdue, today) = DoViews.Today(list, Today);
        Assert.Equal(["Steuer"], overdue.Select(r => r.Task.Content));
        Assert.Equal(["Anrufen 09:00", "Einkaufen"], today.Select(r => r.Task.Content));

        var (_, days) = DoViews.Upcoming(list, Today);
        Assert.Equal(DoViews.UpcomingDays, days.Count);
        Assert.Equal("Heute · Sa. 12. Dez.", days[0].Title);
        Assert.Equal(["Zahnarzt"], days[3].Rows.Select(r => r.Task.Content));

        // a project: without a section first, then the sections; a sub-task under its task
        var groups = DoViews.Project(list, list.Project("p1")!);
        Assert.Equal(["", "Garten"], groups.Select(g => g.Title));
        Assert.Equal([("Zahnarzt", 0), ("Einkaufen", 0), ("Milch", 1)], groups[0].Rows.Select(r => (r.Task.Content, r.Depth)));
        Assert.Equal(1, groups[0].Rows[1].SubTasks);

        // the inbox takes the tasks of a project that is not in the list
        Assert.Contains(DoViews.Project(list, list.Inbox)[0].Rows, r => r.Task.Content == "Verwaist");

        Assert.Equal(["Einkaufen"], DoViews.OfLabel(list, list.Label("l1")!).Select(r => r.Task.Content));
        Assert.Equal(["Zahnarzt"], DoViews.Search(list, "zahn").Select(r => r.Task.Content));

        var (done, total) = DoViews.Completed(list, 0, 10);
        Assert.Equal(2, total);
        Assert.Equal(["Altpapier", "Erledigt alt"], done.Select(e => e.Task.Content));
        Assert.True(done[0].CanReopen);

        var counts = DoViews.Counts(list, Today);
        Assert.Equal((3, 1), (counts.Today, counts.Overdue));
    }

    [Fact]
    public void The_quick_add_preview_reads_what_MatDos_parser_reads()
    {
        var preview = DoBook.Preview(Sample(), "Angebot schreiben morgen 9 Uhr #Haus @wichtig p1", Today, new TimeOnly(8, 0));
        Assert.Equal("Angebot schreiben", preview.Title);
        Assert.Equal(["date", "project", "label", "priority"], preview.Chips.Select(c => c.Kind));
        Assert.Equal("Morgen 09:00", preview.Chips[0].Text);
        Assert.Equal("Haus", preview.Chips[1].Text);
        Assert.Contains(preview.Tokens, t => t.Kind == ThixDo.Core.Parsing.TokenKind.Label);
    }

    [Fact]
    public void The_menu_of_MatDo_is_there_only_while_the_app_is_on()
    {
        var on = Menu.Areas(false, [AppService.View(CloudApps.Find(CloudApps.Do)!, true)]);
        Assert.Contains(on, a => a.Id == CloudApps.Do && a.Href == "/Do" && a.Title == "MatDo");
        var off = Menu.Areas(false, []);
        Assert.DoesNotContain(off, a => a.Id == CloudApps.Do);
        Assert.Equal(CloudApps.Do, Menu.AreaOf("/Do/Task"));
    }

    // ---- against PostgreSQL ----

    [DbFact]
    public async Task The_quick_add_of_the_browser_writes_the_items_ThixDo_reads()
    {
        await using var test = await TestDatabase.CreateAsync();
        var anna = await test.AddUserAsync("anna");
        await Push(test, anna, Item(DoList.ProjectCollection, "p1", """{"id":"p1","revision":1,"name":"Arbeit","color":"#246fe0","sections":[{"id":"s1","name":"Büro","sortOrder":0}]}"""));

        var added = await DoBook.QuickAddAsync(test.NewContext(), Browser(anna), "Angebot schreiben morgen 9:30 #Arbeit /Büro @kunde p2 {freitag}", null, Today, Now);
        Assert.True(added.Ok, added.Error);
        var inbox = await DoBook.QuickAddAsync(test.NewContext(), Browser(anna), "Milch", new QuickAddDefaults(DueDate: Today), Today, Now);
        Assert.True(inbox.Ok, inbox.Error);
        Assert.Equal("Text", (await DoBook.QuickAddAsync(test.NewContext(), Browser(anna), "  ", null, Today, Now)).Field);

        var items = (await SyncService.ChangesAsync(test.NewContext(), Device(anna), CloudApps.Do, 0, 100)).Items;
        var task = Read<TaskItem>(items.Single(i => i.Key == added.Value));
        Assert.Equal(("Angebot schreiben", "p1", "s1", 2), (task.Content, task.ProjectId, task.SectionId, task.Priority));
        Assert.Equal((Today.AddDays(1), new TimeOnly(9, 30), new DateOnly(2026, 12, 18)), (task.DueDate, task.DueTime, task.DeadlineDate));
        Assert.Equal(("MatCloud", 1L, "Web"), (task.UpdatedBy, task.Revision, items.Single(i => i.Key == added.Value).Source));
        var label = Read<TaskLabel>(items.Single(i => i.Collection == DoList.LabelCollection));
        Assert.Equal(["kunde"], new[] { label.Name });
        Assert.Equal([label.Id], task.Labels);

        // the first task into the inbox of a new list writes the inbox, stamped 1970: a device's inbox wins over it
        var inboxItem = items.Single(i => i.Collection == DoList.ProjectCollection && i.Key == DoList.InboxId);
        Assert.Equal(DateTimeOffset.UnixEpoch, inboxItem.UpdatedAt);
        Assert.True(Read<TaskProject>(inboxItem).IsInbox);
        Assert.Equal(DoList.InboxId, Read<TaskItem>(items.Single(i => i.Key == inbox.Value)).ProjectId);
    }

    [DbFact]
    public async Task A_page_that_was_open_while_a_device_changed_the_task_merges_per_field()
    {
        await using var test = await TestDatabase.CreateAsync();
        var anna = await test.AddUserAsync("anna");
        var id = (await DoBook.QuickAddAsync(test.NewContext(), Browser(anna), "Bericht schreiben", null, Today, DateTimeOffset.UtcNow)).Value!;
        var shown = (await DoBook.LoadAsync(test.NewContext(), Browser(anna))).Task(id)!;

        // meanwhile ThixDo changes the description (and writes a field this MatCloud does not know), with a clock that is ahead
        var json = JsonNode.Parse(JsonSerializer.Serialize(shown with { Description = "vom PC", Revision = shown.Revision + 1 }, LibraryFiles.Options))!.AsObject();
        json["newField"] = "bleibt";
        var ahead = DateTimeOffset.UtcNow.AddMinutes(5);
        json["updatedAt"] = ahead.ToString("O");
        await Push(test, anna, new SyncItemDto { Collection = DoList.TaskCollection, Key = id, Data = json.ToJsonString(), UpdatedAt = ahead });

        // the page changes the title and the priority
        var fields = TaskFields.Of(shown);
        var saved = await DoBook.SaveTaskAsync(test.NewContext(), Browser(anna), id, fields with { Content = "Bericht fertig schreiben", Priority = 1 }, fields, shown.Revision, DateTimeOffset.UtcNow);
        Assert.True(saved.Ok, saved.Error);
        Assert.True(saved.Value!.Merged);

        var item = (await SyncService.ChangesAsync(test.NewContext(), Device(anna), CloudApps.Do, 0, 100)).Items.Single(i => i.Key == id);
        var merged = Read<TaskItem>(item);
        Assert.Equal(("Bericht fertig schreiben", 1, "vom PC"), (merged.Content, merged.Priority, merged.Description));
        Assert.Equal("bleibt", JsonNode.Parse(item.Data!)!["newField"]!.GetValue<string>());
        Assert.True(item.UpdatedAt > ahead, "stamped after the device's change, so the cloud keeps it");
        Assert.Equal(shown.Revision + 2, merged.Revision);

        // a field both changed: the page's change wins; a rule that is not MatDo's is refused at its field
        Assert.Equal("Recurrence", (await DoBook.SaveTaskAsync(test.NewContext(), Browser(anna), id, fields with { Recurrence = "jeden Dienstag", DueDate = Today }, fields, 0, Now)).Field);
        Assert.Equal("DueDate", (await DoBook.SaveTaskAsync(test.NewContext(), Browser(anna), id, fields with { Recurrence = "d:1" }, fields, 0, Now)).Field);
    }

    [DbFact]
    public async Task Check_offs_follow_ThixDos_rules_and_the_sub_tasks_go_along()
    {
        await using var test = await TestDatabase.CreateAsync();
        var anna = await test.AddUserAsync("anna");
        var browser = Browser(anna);
        var weekly = (await DoBook.QuickAddAsync(test.NewContext(), browser, "Müll rausbringen jeden Montag", null, Today, Now)).Value!;
        var parent = (await DoBook.QuickAddAsync(test.NewContext(), browser, "Umzug heute", null, Today, Now)).Value!;
        var child = (await DoBook.QuickAddAsync(test.NewContext(), browser, "Kisten packen", new QuickAddDefaults(ParentId: parent), Today, Now)).Value!;

        var list = await DoBook.LoadAsync(test.NewContext(), browser);
        Assert.Equal(new DateOnly(2026, 12, 14), list.Task(weekly)!.DueDate);
        Assert.Equal((parent, list.Task(parent)!.ProjectId), (list.Task(child)!.ParentId, list.Task(child)!.ProjectId));

        // a repeating task moves to its next date and keeps a completion; reopen takes it back
        Assert.True((await DoBook.CompleteAsync(test.NewContext(), browser, weekly, "Anna", Today, Now)).Ok);
        list = await DoBook.LoadAsync(test.NewContext(), browser);
        Assert.Equal((false, new DateOnly(2026, 12, 21)), (list.Task(weekly)!.IsCompleted, list.Task(weekly)!.DueDate));
        Assert.Equal("Anna", list.Task(weekly)!.Completions.Single().By);
        Assert.True((await DoBook.ReopenAsync(test.NewContext(), browser, weekly, Now)).Ok);
        Assert.Equal(new DateOnly(2026, 12, 14), (await DoBook.LoadAsync(test.NewContext(), browser)).Task(weekly)!.DueDate);

        // a task completed takes its open sub-tasks along; deleting it too
        Assert.True((await DoBook.CompleteAsync(test.NewContext(), browser, parent, "Anna", Today, Now)).Ok);
        list = await DoBook.LoadAsync(test.NewContext(), browser);
        Assert.True(list.Task(child)!.IsCompleted);
        Assert.Equal(2, DoViews.Completed(list, 0, 10).Total);
        Assert.True((await DoBook.DeleteTaskAsync(test.NewContext(), browser, parent, Now)).Ok);
        var tombstones = (await SyncService.ChangesAsync(test.NewContext(), Device(anna), CloudApps.Do, 0, 100)).Items.Where(i => i.IsDeleted).Select(i => i.Key);
        Assert.Equal(new[] { child, parent }.Order(), tombstones.Order());
        Assert.True((await DoBook.CompleteAsync(test.NewContext(), browser, parent, "Anna", Today, Now)).NotFound);

        // another day: tomorrow, and all overdue onto today
        Assert.True((await DoBook.SetDueAsync(test.NewContext(), browser, weekly, Today.AddDays(-3), Now)).Ok);
        Assert.Equal(new DateOnly(2026, 12, 14), (await DoBook.LoadAsync(test.NewContext(), browser)).Task(weekly)!.DueDate);
    }

    [DbFact]
    public async Task Projects_sections_and_labels_are_kept_like_ThixDo_keeps_them()
    {
        await using var test = await TestDatabase.CreateAsync();
        var anna = await test.AddUserAsync("anna");
        var browser = Browser(anna);
        var project = await DoBook.SaveProjectAsync(test.NewContext(), browser, null, new ProjectFields("Garten", "#299438", true, false, ProjectViews.Board), null, 0, Now);
        Assert.True(project.Ok, project.Error);
        Assert.Equal("Name", (await DoBook.SaveProjectAsync(test.NewContext(), browser, null, new ProjectFields("garten", "#299438", false, false, "list"), null, 0, Now)).Field);
        Assert.Equal("Name", (await DoBook.SaveProjectAsync(test.NewContext(), browser, null, new ProjectFields("Eingang", "#299438", false, false, "list"), null, 0, Now)).Field);
        Assert.Equal("Color", (await DoBook.SaveProjectAsync(test.NewContext(), browser, null, new ProjectFields("Rot", "#ff0000", false, false, "list"), null, 0, Now)).Field);
        var pid = project.Value!.Id;

        Assert.True((await DoBook.AddSectionAsync(test.NewContext(), browser, pid, "Beete", Now)).Ok);
        Assert.True((await DoBook.AddSectionAsync(test.NewContext(), browser, pid, "Rasen", Now)).Ok);
        Assert.Equal("Section", (await DoBook.AddSectionAsync(test.NewContext(), browser, pid, "rasen", Now)).Field);
        var list = await DoBook.LoadAsync(test.NewContext(), browser);
        var rasen = list.Project(pid)!.Sections.Single(s => s.Name == "Rasen").Id;
        Assert.True((await DoBook.MoveSectionAsync(test.NewContext(), browser, pid, rasen, -1, Now)).Ok);
        var task = (await DoBook.QuickAddAsync(test.NewContext(), browser, "Mähen #Garten /Rasen @draußen", null, Today, Now)).Value!;
        list = await DoBook.LoadAsync(test.NewContext(), browser);
        Assert.Equal(["Rasen", "Beete"], list.Project(pid)!.Sections.OrderBy(s => s.SortOrder).Select(s => s.Name));
        Assert.Equal((ProjectViews.Board, true), (list.Project(pid)!.View, list.Project(pid)!.IsFavorite));
        Assert.Equal(rasen, list.Task(task)!.SectionId);

        // the section goes, its task stays without one; the label goes, the task loses it
        Assert.True((await DoBook.DeleteSectionAsync(test.NewContext(), browser, pid, rasen, Now)).Ok);
        var labelId = list.Labels.Single().Id;
        Assert.Equal("Name", (await DoBook.SaveLabelAsync(test.NewContext(), browser, null, new LabelFields("zwei Worte", "#808080", false), null, 0, Now)).Field);
        Assert.True((await DoBook.DeleteLabelAsync(test.NewContext(), browser, labelId, Now)).Ok);
        list = await DoBook.LoadAsync(test.NewContext(), browser);
        Assert.Equal((null, 0), (list.Task(task)!.SectionId, list.Task(task)!.Labels.Count));

        // the inbox cannot go; a project goes with its tasks
        Assert.Equal("Den Eingang kann man nicht löschen.", (await DoBook.DeleteProjectAsync(test.NewContext(), browser, DoList.InboxId, Now)).Error);
        Assert.True((await DoBook.DeleteProjectAsync(test.NewContext(), browser, pid, Now)).Ok);
        list = await DoBook.LoadAsync(test.NewContext(), browser);
        Assert.Empty(list.Tasks);
        Assert.Empty(list.ActiveProjects);
    }

    [DbFact]
    public async Task Only_the_browser_of_the_account_reaches_the_pages_and_only_while_the_app_is_on()
    {
        await using var test = await TestDatabase.CreateAsync();
        var anna = await test.AddUserAsync("anna");
        var admin = await test.AddUserAsync("admin", admin: true);
        await Push(test, anna, Item(DoList.TaskCollection, "t1", """{"id":"t1","projectId":"inbox","content":"Annas Aufgabe"}"""));

        await Assert.ThrowsAsync<NotAllowedException>(() => DoBook.LoadAsync(test.NewContext(), Device(anna)));
        Assert.Empty((await DoBook.LoadAsync(test.NewContext(), Browser(admin))).Tasks);
        Assert.Single((await DoBook.LoadAsync(test.NewContext(), Browser(anna))).Tasks);

        AppService.Forget();
        Assert.True((await AppService.SetEnabledAsync(test.NewContext(), Browser(admin), CloudApps.Do, false)).Ok);
        await Assert.ThrowsAsync<NotAllowedException>(() => DoBook.LoadAsync(test.NewContext(), Browser(anna)));
        await Assert.ThrowsAsync<NotAllowedException>(() => DoBook.QuickAddAsync(test.NewContext(), Browser(anna), "x", null, Today, Now));
        Assert.True((await AppService.SetEnabledAsync(test.NewContext(), Browser(admin), CloudApps.Do, true)).Ok);
        AppService.Forget();
    }

    [DbFact]
    public async Task The_pages_show_add_edit_and_check_off_tasks_and_the_menu_follows_the_app()
    {
        await using var test = await TestDatabase.CreateAsync();
        await test.AddUserAsync("anna", password: "anna-password");
        var admin = await test.AddUserAsync("admin", admin: true);
        await using var app = TestApp.Create(test);
        var browser = await SignInAsync(app);

        var today = await browser.GetStringAsync("/Do");
        Assert.Contains("data-app=\"matdo\"", today);
        Assert.Contains("Alles erledigt für heute", today);
        Assert.Contains("href=\"/Do/Inbox\"", today);
        Assert.Contains("href=\"/Do\"", await browser.GetStringAsync("/"));

        // the quick add (a form without the script) and the live chips
        var added = await browser.PostAsync("/Do/Act?handler=Add", Form(today, ("Text", "Steuer machen heute 18 Uhr p1"), ("ReturnUrl", "/Do"), ("DueDate", "")));
        Assert.Equal(HttpStatusCode.Redirect, added.StatusCode);
        today = await browser.GetStringAsync("/Do");
        Assert.Contains("Steuer machen", today);
        var id = Regex.Match(today, "/Do/Task\\?id=([0-9a-f-]{36})").Groups[1].Value;
        var parse = await browser.PostAsync("/live/do/parse", Form(today, ("text", "Zahnarzt übermorgen #Eingang")));
        var answer = JsonNode.Parse(await parse.Content.ReadAsStringAsync())!;
        Assert.Equal("Zahnarzt", answer["title"]!.GetValue<string>());

        // the task page saves, the check-off of a row answers the script with 204
        var page = await browser.GetStringAsync("/Do/Task?id=" + id);
        var shown = WebUtility.HtmlDecode(Regex.Match(page, "name=\"Shown\" value=\"([^\"]+)\"").Groups[1].Value);
        var saved = await browser.PostAsync("/Do/Task?id=" + id, Form(page, ("TaskTitle", "Steuererklärung"), ("Description", ""), ("Place", "inbox|"),
            ("DueDate", "2026-12-20"), ("DueTime", ""), ("Recurrence", ""), ("DeadlineDate", ""), ("Priority", "2"), ("Shown", shown), ("ShownRevision", "1")));
        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        Assert.Contains("Steuererklärung", WebUtility.HtmlDecode(await browser.GetStringAsync("/Do/Upcoming")) + WebUtility.HtmlDecode(await browser.GetStringAsync("/Do/Inbox")));
        var check = new HttpRequestMessage(HttpMethod.Post, "/Do/Act?handler=Complete") { Content = Form(page, ("id", id), ("ReturnUrl", "/Do")) };
        check.Headers.Add("X-Requested-With", "fetch");
        Assert.Equal(HttpStatusCode.NoContent, (await browser.SendAsync(check)).StatusCode);
        Assert.Contains("Steuererklärung", WebUtility.HtmlDecode(await browser.GetStringAsync("/Do/Completed")));

        foreach (var path in new[] { "/Do/Projects", "/Do/ProjectEdit", "/Do/Labels", "/Do/LabelEdit", "/Do/Search?q=x", "/Do/Add", "/Do/ProjectEdit?id=inbox" })
        {
            Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync(path)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync("/Do/Task?id=gone")).StatusCode);
        var latest = await browser.GetFromJsonAsync<Dictionary<string, long>>("/live/do/revision?since=0&timeout=1");
        Assert.True(latest!["latest"] > 0);

        // switched off: no menu entry, the pages refuse
        Assert.True((await AppService.SetEnabledAsync(test.NewContext(), Browser(admin), CloudApps.Do, false)).Ok);
        AppService.Forget();
        Assert.DoesNotContain("href=\"/Do\"", await browser.GetStringAsync("/"));
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync("/Do")).StatusCode);
        AppService.Forget();
    }

    // ---- helpers ----

    private static DoList Sample()
    {
        var stamp = "\"updatedAt\":\"2026-12-01T10:00:00+01:00\"";
        return DoList.From([
            Item(DoList.ProjectCollection, "p1", $$"""{"id":"p1",{{stamp}},"name":"Haus","color":"#299438","sections":[{"id":"s1","name":"Garten","sortOrder":0}]}"""),
            Item(DoList.LabelCollection, "l1", """{"id":"l1","name":"wichtig","color":"#d03d33"}"""),
            Item(DoList.TaskCollection, "a", """{"id":"a","projectId":"p1","content":"Einkaufen","dueDate":"2026-12-12","labels":["l1"],"sortOrder":1}"""),
            Item(DoList.TaskCollection, "b", """{"id":"b","projectId":"p1","parentId":"a","content":"Milch"}"""),
            Item(DoList.TaskCollection, "c", """{"id":"c","projectId":"inbox","content":"Anrufen 09:00","dueDate":"2026-12-12","dueTime":"09:00"}"""),
            Item(DoList.TaskCollection, "d", """{"id":"d","projectId":"p1","sectionId":"s1","content":"Steuer","dueDate":"2026-12-10"}"""),
            Item(DoList.TaskCollection, "e", """{"id":"e","projectId":"p1","content":"Zahnarzt","dueDate":"2026-12-15","description":"Kontrolle"}"""),
            Item(DoList.TaskCollection, "f", """{"id":"f","projectId":"gone","content":"Verwaist"}"""),
            Item(DoList.TaskCollection, "g", """{"id":"g","projectId":"p1","content":"Altpapier","isCompleted":true,"completedAt":"2026-12-11T18:00:00+01:00","completions":[{"id":"c1","at":"2026-12-11T18:00:00+01:00","by":"Anna"}]}"""),
            Item(DoList.TaskCollection, "h", """{"id":"h","projectId":"p1","content":"Erledigt alt","isCompleted":true,"completedAt":"2026-11-01T18:00:00+01:00"}"""),
        ], 1);
    }

    private static SyncItemDto Item(string collection, string key, string data)
        => new() { Collection = collection, Key = key, Data = data, UpdatedAt = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero) };

    private static T Read<T>(SyncItemDto item) => JsonSerializer.Deserialize<T>(item.Data!, LibraryFiles.Options)!;

    private static async Task Push(TestDatabase test, User user, params SyncItemDto[] items)
    {
        var result = await SyncService.PushAsync(test.NewContext(), Device(user), CloudApps.Do, new SyncPushRequest(items));
        Assert.All(result.Results, r => Assert.True(r.Applied));
    }

    private static async Task<HttpClient> SignInAsync(WebApplicationFactory<Program> app)
    {
        var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        var login = await client.GetStringAsync("/Account/Login");
        var answer = await client.PostAsync("/Account/Login", Form(login, ("UserName", "anna"), ("Password", "anna-password")));
        Assert.Equal(HttpStatusCode.Redirect, answer.StatusCode);
        return client;
    }

    private static FormUrlEncodedContent Form(string page, params (string Name, string Value)[] fields)
    {
        var token = Regex.Match(page, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        return new FormUrlEncodedContent(fields.Select(f => new KeyValuePair<string, string>(f.Name, f.Value)).Append(new("__RequestVerificationToken", token)));
    }

    private static string Root()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "MatCloud.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("MatCloud.slnx not found.");
    }
}
