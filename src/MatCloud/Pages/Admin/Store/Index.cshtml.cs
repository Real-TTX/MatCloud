using MatCloud.Core.Business;
using MatCloud.Core.Web;
using MatPlatform;
using Microsoft.AspNetCore.Mvc;

namespace MatCloud.Pages.Admin.Store;

/// <summary>
/// The store of the Thix apps (administrators only): the issuer of the tickets of ThixLauncher, the entry for the store (issuer + public keys, to copy
/// into the setting "Vertrauenswürdige MatClouds" of thix-store) and the signing keys with their rotation (ThixLauncher docs/PERSONAL-APPS.md §4.4, §8.3).
/// </summary>
public sealed class IndexModel(MatPlatformSettings platform, StoreSigningKeys keys) : AppPageModel
{
    public const string ReplaceText = "Eintrag im Store ersetzen.";

    /// <summary>The issuer of the tickets (null without a public address).</summary>
    public string? Issuer { get; private set; }

    /// <summary>Why the issuer cannot sign tickets, or null.</summary>
    public string? IssuerProblem { get; private set; }

    /// <summary>The public address comes from <c>MAT_PUBLIC_URL</c> (then it is not changed under Administration › System).</summary>
    public bool IssuerFixed => platform.AppPublicUrl is { Length: > 0 };

    /// <summary>The entry for the store, or null while the issuer is not an https address.</summary>
    public string? Entry { get; private set; }

    public StoreKeyOverview Keys { get; private set; } = null!;

    public async Task OnGetAsync() => await LoadAsync();

    public async Task<IActionResult> OnPostPrepareAsync()
        => Done(await StoreTicketService.PrepareKeyAsync(Db, Actor, keys, HttpContext.RequestAborted), "Neuer Schlüssel vorbereitet. " + ReplaceText);

    public async Task<IActionResult> OnPostActivateAsync()
        => Done(await StoreTicketService.ActivateKeyAsync(Db, Actor, keys, HttpContext.RequestAborted), "Vorbereiteter Schlüssel aktiviert. " + ReplaceText);

    public async Task<IActionResult> OnPostRemoveRetiredAsync()
        => Done(await StoreTicketService.RemoveRetiredKeysAsync(Db, Actor, keys, HttpContext.RequestAborted), "Ausgemusterte Schlüssel entfernt. " + ReplaceText);

    public async Task<IActionResult> OnPostRegenerateAsync()
        => Done(await StoreTicketService.RegenerateKeyAsync(Db, Actor, keys, HttpContext.RequestAborted), "Neuer Schlüssel erzeugt. " + ReplaceText);

    private IActionResult Done(Outcome outcome, string message)
    {
        if (outcome.Ok)
        {
            Flash(message);
        }
        else
        {
            FlashError(outcome.Error!);
        }

        return RedirectToPage();
    }

    private async Task LoadAsync()
    {
        var ct = HttpContext.RequestAborted;
        Keys = await StoreTicketService.KeysAsync(Db, Actor, keys, ct);
        Issuer = await StoreTicketService.IssuerAsync(Db, platform, ct);
        IssuerProblem = StoreTicketService.IssuerProblem(Issuer);
        var entry = await StoreTicketService.StoreEntryAsync(Db, Actor, keys, platform, ct);
        Entry = entry.Ok ? entry.Value : null;
    }
}
