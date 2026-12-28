using System.Globalization;
using MatCloud.Core.Business;
using MatCloud.Core.Web;
using Microsoft.AspNetCore.Mvc;

namespace MatCloud.Pages.Admin.Plans;

/// <summary>A plan: create, change, delete (administrators only; the business layer checks it again).</summary>
public sealed class EditModel : AppPageModel
{
    [BindProperty(SupportsGet = true)]
    public long? Id { get; set; }

    [BindProperty]
    public string Name { get; set; } = string.Empty;

    /// <summary>The space in GB as typed ("1", "0,5", "50"); empty: no limit.</summary>
    [BindProperty]
    public string QuotaGb { get; set; } = string.Empty;

    [BindProperty]
    public bool IsDefault { get; set; }

    /// <summary>Whether the plan is the default now (it cannot be deleted, and stays the default until another one becomes it).</summary>
    public bool WasDefault { get; private set; }

    public int Accounts { get; private set; }

    public bool IsNew => Id is null;

    public async Task<IActionResult> OnGetAsync()
    {
        if (IsNew)
        {
            QuotaGb = "1";
            return Page();
        }

        var outcome = await StorageService.PlanAsync(Db, Actor, Id!.Value, HttpContext.RequestAborted);
        if (!outcome.Ok)
        {
            return NotFound();
        }

        var plan = outcome.Value!;
        Name = plan.Name;
        QuotaGb = plan.QuotaBytes is { } bytes ? ((decimal)bytes / StorageService.Gigabyte).ToString("0.###", CultureInfo.GetCultureInfo("de-DE")) : string.Empty;
        IsDefault = WasDefault = plan.IsDefault;
        Accounts = plan.Accounts;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        decimal? gb = null;
        var typed = (QuotaGb ?? string.Empty).Trim().Replace(" ", string.Empty);
        if (typed.Length > 0)
        {
            if (!decimal.TryParse(typed.Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var value))
            {
                AddError("QuotaGb", "Bitte eine Zahl in GB eingeben, zum Beispiel 1 oder 0,5 – oder leer lassen für unbegrenzt.");
                await LoadAsync();
                return Page();
            }

            gb = value;
        }

        var outcome = await StorageService.SavePlanAsync(Db, Actor, new PlanInput(Id, Name, gb, IsDefault), HttpContext.RequestAborted);
        if (outcome.NotFound)
        {
            return NotFound();
        }

        if (!outcome.Ok)
        {
            AddError(outcome.Field, outcome.Error);
            await LoadAsync();
            return Page();
        }

        Flash(IsNew ? "Tarif angelegt." : "Gespeichert.");
        return Redirect("/Admin/Plans");
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        if (IsNew)
        {
            return NotFound();
        }

        var outcome = await StorageService.DeletePlanAsync(Db, Actor, Id!.Value, HttpContext.RequestAborted);
        if (outcome.NotFound)
        {
            return NotFound();
        }

        if (!outcome.Ok)
        {
            FlashError(outcome.Error!);
            return RedirectToPage(new { id = Id });
        }

        Flash("Tarif gelöscht. Seine Konten haben jetzt den Standardtarif.");
        return Redirect("/Admin/Plans");
    }

    private async Task LoadAsync()
    {
        if (!IsNew && (await StorageService.PlanAsync(Db, Actor, Id!.Value, HttpContext.RequestAborted)).Value is { } plan)
        {
            WasDefault = plan.IsDefault;
            Accounts = plan.Accounts;
        }
    }
}
