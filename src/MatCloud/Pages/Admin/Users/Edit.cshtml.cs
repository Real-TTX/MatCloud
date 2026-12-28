using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using MatCloud.Core.Business;
using MatCloud.Core.Web;

namespace MatCloud.Pages.Admin.Users;

/// <summary>An account: create, change, delete (administrators only; the business layer checks it again).</summary>
public sealed class EditModel(BackupStore backups) : AppPageModel
{
    public static readonly IReadOnlyList<Choice> Roles = [new("user", "Benutzer"), new("admin", "Administrator", "Verwaltet die Konten dieser Cloud")];

    [BindProperty(SupportsGet = true)]
    public long? Id { get; set; }

    [BindProperty]
    public string UserName { get; set; } = string.Empty;

    [BindProperty]
    public string DisplayName { get; set; } = string.Empty;

    [BindProperty]
    public string Role { get; set; } = "user";

    [BindProperty]
    public bool IsActive { get; set; } = true;

    [BindProperty]
    public string Password { get; set; } = string.Empty;

    [BindProperty]
    public bool MailAllowed { get; set; } = true;

    [BindProperty]
    public int? MailDailyLimit { get; set; }

    [BindProperty]
    public int? MailMonthlyLimit { get; set; }

    /// <summary>The switch „Brücken erlauben“ (administrators may have bridges anyway).</summary>
    [BindProperty]
    public bool MayBridge { get; set; }

    /// <summary>The mail limits of the account (null for a new one).</summary>
    public MailUserLimit? Mail { get; private set; }

    /// <summary>The value of the default plan in the choice (any value that is no id means the default).</summary>
    public const string DefaultPlan = "default";

    /// <summary>The plan of the account: a plan's id, or <see cref="DefaultPlan"/>.</summary>
    [BindProperty]
    public string PlanId { get; set; } = DefaultPlan;

    /// <summary>The plans to choose from (the first: the default).</summary>
    public IReadOnlyList<Choice> PlanChoices { get; private set; } = [];

    /// <summary>The space of the account now (null for a new one).</summary>
    public AccountStorage? Storage { get; private set; }

    public bool IsNew => Id is null;

    public bool IsSelf => Id == Me.Snapshot?.Id;

    public async Task<IActionResult> OnGetAsync()
    {
        if (IsNew)
        {
            await LoadStorageAsync();
            return Page();
        }

        var outcome = await UserService.GetAsync(Db, Actor, Id!.Value);
        if (!outcome.Ok)
        {
            return NotFound();
        }

        var user = outcome.Value!;
        UserName = user.UserName;
        DisplayName = user.DisplayName;
        Role = user.IsAdmin ? "admin" : "user";
        IsActive = user.IsActive;
        MayBridge = await BridgeService.IsAllowedAsync(Db, Actor, Id.Value, HttpContext.RequestAborted);
        Mail = await MailService.UserLimitAsync(Db, Actor, Id.Value, HttpContext.RequestAborted);
        MailAllowed = !(Mail?.Blocked ?? false);
        MailDailyLimit = Mail?.DailyLimit;
        MailMonthlyLimit = Mail?.MonthlyLimit;
        PlanId = await StorageService.AssignedPlanAsync(Db, Actor, Id.Value, HttpContext.RequestAborted) is { } plan ? plan.ToString(CultureInfo.InvariantCulture) : DefaultPlan;
        await LoadStorageAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var outcome = await UserService.SaveAsync(Db, Actor, new UserInput(Id, UserName, DisplayName, Role == "admin", IsActive, Password));
        if (outcome.NotFound)
        {
            return NotFound();
        }

        if (!outcome.Ok)
        {
            AddError(outcome.Field, outcome.Error);
            await LoadMailAsync();
            return Page();
        }

        if (!IsNew)
        {
            var mail = await MailService.SaveUserLimitAsync(Db, Actor, Id!.Value, new MailUserLimitInput(!MailAllowed, MailDailyLimit, MailMonthlyLimit),
                HttpContext.RequestAborted);
            if (!mail.Ok)
            {
                AddError(mail.Field, mail.Error);
                await LoadMailAsync();
                return Page();
            }
        }

        // the bridges and the plan (a new account too: the account exists now)
        await BridgeService.SetAllowedAsync(Db, Actor, Id ?? outcome.Value, MayBridge, HttpContext.RequestAborted);
        var assigned = await StorageService.AssignAsync(Db, Actor, Id ?? outcome.Value,
            long.TryParse(PlanId, NumberStyles.None, CultureInfo.InvariantCulture, out var planId) ? planId : null, HttpContext.RequestAborted);
        if (!assigned.Ok)
        {
            FlashError(assigned.Error ?? "Der Tarif wurde nicht gespeichert.");
            return Redirect($"/Admin/Users/Edit?id={Id ?? outcome.Value}");
        }

        Flash(IsNew ? "Benutzer angelegt. Das Passwort muss bei der ersten Anmeldung geändert werden." : "Gespeichert.");
        return Redirect("/Admin/Users");
    }

    private async Task LoadMailAsync()
    {
        Mail = IsNew ? null : await MailService.UserLimitAsync(Db, Actor, Id!.Value, HttpContext.RequestAborted);
        await LoadStorageAsync();
    }

    private async Task LoadStorageAsync()
    {
        var plans = await StorageService.PlansAsync(Db, Actor, HttpContext.RequestAborted);
        PlanChoices = [.. plans.OrderByDescending(p => p.IsDefault)
            .Select(p => new Choice(p.IsDefault ? DefaultPlan : p.Id.ToString(CultureInfo.InvariantCulture), $"{p.Name} · {StorageService.QuotaText(p.QuotaBytes)}{(p.IsDefault ? " (Standard)" : "")}"))];
        Storage = IsNew ? null : await StorageService.OfAccountAsync(Db, backups, Actor, Id!.Value, HttpContext.RequestAborted);
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        if (IsNew)
        {
            return NotFound();
        }

        var outcome = await UserService.DeleteAsync(Db, Actor, Id!.Value);
        if (outcome.NotFound)
        {
            return NotFound();
        }

        if (!outcome.Ok)
        {
            FlashError(outcome.Error!);
            return RedirectToPage(new { id = Id });
        }

        BackupService.DeleteAll(backups, Id.Value, null);
        Flash("Benutzer gelöscht – mit allen Einträgen, Sicherungen und Geräten.");
        return Redirect("/Admin/Users");
    }
}
