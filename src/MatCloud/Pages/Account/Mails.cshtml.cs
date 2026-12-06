using MatCloud.Contract;
using MatCloud.Core.Business;
using MatCloud.Core.Web;

namespace MatCloud.Pages.Account;

/// <summary>
/// The tab "Gesendete Mails": what the apps of the account sent through the cloud (an invoice of ThixBill on ANNA-PC) – when, where to, the subject and
/// whether the mail server took it. Never the text; kept for <see cref="MailService.KeepDays"/> days.
/// </summary>
public sealed class MailsModel(MailSetup mail) : AppPageModel
{
    public ToolbarModel Toolbar { get; private set; } = null!;

    public IReadOnlyList<SentMailRow> Items { get; private set; } = [];

    public Contract.Mail.MailStatus Status { get; private set; } = null!;

    public async Task OnGetAsync()
    {
        var search = ListQuery.Text(Request, "q");
        var app = ListQuery.Choice(Request, "app", [.. CloudApps.All.Select(a => a.Id)]);
        var (items, total) = await MailService.SentAsync(Db, Actor, search, app, ct: HttpContext.RequestAborted);
        Items = items;
        Status = await MailService.StatusAsync(Db, Actor, mail, HttpContext.RequestAborted);
        Toolbar = new ToolbarModel
        {
            Id = "mails",
            Action = "/Account/Mails",
            Label = "Gesendete Mails",
            Search = search,
            SearchPlaceholder = "Empfänger oder Betreff",
            Filters = [new FilterField("app", "App", [.. CloudApps.All.Select(a => new FilterOption(a.Id, a.Name))], app)],
            Total = total,
            Matching = items.Count,
            Noun = "Mails",
            NounOne = "Mail",
        };
    }
}
