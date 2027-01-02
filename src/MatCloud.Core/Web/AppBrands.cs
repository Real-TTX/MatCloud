using MatCloud.Contract;
using MatCloud.Core.Modules;
using Microsoft.AspNetCore.Html;

namespace MatCloud.Core.Web;

/// <summary>
/// How an app looks in MatCloud: its name, its logo and its colour (<see cref="DataApp"/> picks the accent in app.css: <c>[data-app="matnote"]</c>).
/// MatCloud itself is a brand too. The pages of an app module (<c>/Clip</c>, <c>/Note</c>) wear the brand of their app: logo and name above the menu,
/// the accent, the title of the tab, the favicon and a manifest of their own, so that the app can be installed on its own (<c>/Note/manifest.webmanifest</c>).
/// </summary>
/// <param name="Prefix">The first part of the word mark ("Mat" of "MatNote"); the rest is drawn in the accent.</param>
/// <param name="Logo">The app icon in full detail (36 px and up).</param>
/// <param name="Favicon">The app icon for 16 to 32 px.</param>
/// <param name="Icon256">A PNG for the manifest, null for MatCloud (it has its own manifest).</param>
public sealed record AppBrand(string AppId, string Name, string Prefix, string DataApp, string Logo, string Favicon, string? Icon256, string? Icon512)
{
    /// <summary>The rest of the word mark ("Note" of "MatNote").</summary>
    public string Suffix => Name[Prefix.Length..];

    /// <summary>The address of the app's pages, or "/" for MatCloud.</summary>
    public string Home => CloudModules.Find(AppId)?.Home ?? "/";

    public bool IsCloud => AppId == AppBrands.Cloud.AppId;

    /// <summary>The logo as an image (decorative next to the name: the name says it).</summary>
    public IHtmlContent Image(int px, string? cls = null, bool decorative = true)
        => new HtmlString($"<img class=\"mc-logo{(cls is null ? string.Empty : " " + cls)}\" src=\"{Logo}\" alt=\"{(decorative ? string.Empty : Name)}\" width=\"{px}\" height=\"{px}\" />");
}

public static class AppBrands
{
    public static readonly AppBrand Cloud = new("matcloud", Ui.AppName, "Mat", Ui.AppId, "/img/logo.svg", "/img/favicon.svg", null, null);

    private static readonly Dictionary<string, AppBrand> Apps = new(StringComparer.Ordinal)
    {
        [CloudApps.Clip] = new(CloudApps.Clip, "ThixClip", "Thix", "thixclip", "/img/apps/thixclip.svg", "/img/apps/thixclip-small.svg", "/img/apps/thixclip-256.png", "/img/apps/thixclip-512.png"),
        [CloudApps.Note] = new(CloudApps.Note, "MatNote", "Mat", "matnote", "/img/apps/matnote.svg", "/img/apps/matnote-small.svg", "/img/apps/matnote-256.png", "/img/apps/matnote-512.png"),
        [CloudApps.Calendar] = new(CloudApps.Calendar, "ThixCalendar", "Thix", "thixcalendar", "/img/apps/thixcalendar.svg", "/img/apps/thixcalendar-small.svg", "/img/apps/thixcalendar-256.png", "/img/apps/thixcalendar-512.png"),
        [CloudApps.Drive] = new(CloudApps.Drive, "MatDrive", "Mat", "matdrive", "/img/apps/thixdrive.svg", "/img/apps/thixdrive-small.svg", "/img/apps/thixdrive-256.png", "/img/apps/thixdrive-512.png"),
        [CloudApps.Write] = new(CloudApps.Write, "ThixWrite", "Thix", "thixwrite", "/img/apps/thixwrite.svg", "/img/apps/thixwrite-small.svg", "/img/apps/thixwrite-256.png", "/img/apps/thixwrite-512.png"),
        [CloudApps.Calc] = new(CloudApps.Calc, "ThixCalc", "Thix", "thixcalc", "/img/apps/thixcalc.svg", "/img/apps/thixcalc-small.svg", "/img/apps/thixcalc-256.png", "/img/apps/thixcalc-512.png"),
        [CloudApps.Show] = new(CloudApps.Show, "ThixShow", "Thix", "thixshow", "/img/apps/thixshow.svg", "/img/apps/thixshow-small.svg", "/img/apps/thixshow-256.png", "/img/apps/thixshow-512.png"),
        [CloudApps.Tunnel] = new(CloudApps.Tunnel, "ThixTunnel", "Thix", "thixtunnel", "/img/apps/thixtunnel.svg", "/img/apps/thixtunnel.svg", null, null),
        [CloudApps.Launcher] = new(CloudApps.Launcher, "MatLauncher", "Mat", "matlauncher", "/img/apps/matlauncher.svg", "/img/apps/matlauncher.svg", null, null),
        [CloudApps.Fred] = new(CloudApps.Fred, "ThixFred", "Thix", "thixfred", "/img/apps/thixfred.svg", "/img/apps/thixfred-small.svg", "/img/apps/thixfred-256.png", "/img/apps/thixfred-512.png"),
        [CloudApps.Contacts] = new(CloudApps.Contacts, "ThixContacts", "Thix", "thixcontacts", "/img/apps/thixcontacts.svg", "/img/apps/thixcontacts-small.svg", "/img/apps/thixcontacts-256.png", "/img/apps/thixcontacts-512.png"),
        [CloudApps.Mail] = new(CloudApps.Mail, "ThixMail", "Thix", "thixmail", "/img/apps/thixmail.svg", "/img/apps/thixmail-small.svg", "/img/apps/thixmail-256.png", "/img/apps/thixmail-512.png"),
        [CloudApps.Space] = new(CloudApps.Space, "ThixSpace", "Thix", "thixspace", "/img/apps/thixspace.svg", "/img/apps/thixspace-small.svg", "/img/apps/thixspace-256.png", "/img/apps/thixspace-512.png"),
        [CloudApps.Sync] = new(CloudApps.Sync, "ThixSync", "Thix", "thixsync", "/img/apps/thixsync.svg", "/img/apps/thixsync-small.svg", "/img/apps/thixsync-256.png", "/img/apps/thixsync-512.png"),
        [CloudApps.Gate] = new(CloudApps.Gate, "MatGate", "Mat", "matgate", "/img/apps/matgate.svg", "/img/apps/matgate-small.svg", "/img/apps/matgate-256.png", "/img/apps/matgate-512.png"),
        [CloudApps.Pdf] = new(CloudApps.Pdf, "ThixPdf", "Thix", "thixpdf", "/img/apps/thixpdf.svg", "/img/apps/thixpdf-small.svg", "/img/apps/thixpdf-256.png", "/img/apps/thixpdf-512.png"),
        [CloudApps.Scribe] = new(CloudApps.Scribe, "ThixScribe", "Thix", "thixscribe", "/img/apps/thixscribe.svg", "/img/apps/thixscribe-small.svg", "/img/apps/thixscribe-256.png", "/img/apps/thixscribe-512.png"),
        [CloudApps.Dock] = new(CloudApps.Dock, "ThixDock", "Thix", "thixdock", "/img/apps/thixdock.svg", "/img/apps/thixdock-small.svg", "/img/apps/thixdock-256.png", "/img/apps/thixdock-512.png"),
        [CloudApps.Office] = new(CloudApps.Office, "MatOffice", "Mat", "matoffice", "/img/apps/matoffice.svg", "/img/apps/matoffice-small.svg", "/img/apps/matoffice-192.png", "/img/apps/matoffice-512.png"),
        [CloudApps.Komma] = new(CloudApps.Komma, "KommasKorrektus", "Kommas", "kommaskorrektus", "/img/apps/kommaskorrektus.svg", "/img/apps/kommaskorrektus-small.svg", "/img/apps/kommaskorrektus-256.png", "/img/apps/kommaskorrektus-512.png"),
        [CloudApps.Photo] = new(CloudApps.Photo, "MatPhoto", "Mat", "matphoto", "/img/apps/matphoto.svg", "/img/apps/matphoto-small.svg", "/img/apps/matphoto-256.png", "/img/apps/matphoto-512.png"),
        [CloudApps.Flash] = new(CloudApps.Flash, "ThixFlash", "Thix", "thixflash", "/img/apps/thixflash.svg", "/img/apps/thixflash-small.svg", "/img/apps/thixflash-256.png", "/img/apps/thixflash-512.png"),
        [CloudApps.Clean] = new(CloudApps.Clean, "ThixCleaner", "Thix", "thixcleaner", "/img/apps/thixcleaner.svg", "/img/apps/thixcleaner-small.svg", "/img/apps/thixcleaner-256.png", "/img/apps/thixcleaner-512.png"),
        [CloudApps.Sense] = new(CloudApps.Sense, "ThixSense", "Thix", "thixsense", "/img/apps/thixsense.svg", "/img/apps/thixsense-small.svg", "/img/apps/thixsense-256.png", "/img/apps/thixsense-512.png"),
        [CloudApps.Bar] = new(CloudApps.Bar, "ThixBar", "Thix", "thixbar", "/img/apps/thixbar.svg", "/img/apps/thixbar-small.svg", "/img/apps/thixbar-256.png", "/img/apps/thixbar-512.png"),
        [CloudApps.Glide] = new(CloudApps.Glide, "ThixGlide", "Thix", "thixglide", "/img/apps/thixglide.svg", "/img/apps/thixglide-small.svg", "/img/apps/thixglide-256.png", "/img/apps/thixglide-512.png"),
        [CloudApps.Paper] = new(CloudApps.Paper, "MatPaper", "Mat", "matpaper", "/img/apps/matpaper.svg", "/img/apps/matpaper-small.svg", "/img/apps/matpaper-256.png", "/img/apps/matpaper-512.png"),
        [CloudApps.Bill] = new(CloudApps.Bill, "MatBill", "Mat", "matbill", "/img/apps/matbill.svg", "/img/apps/matbill-small.svg", "/img/apps/matbill-256.png", "/img/apps/matbill-512.png"),
        [CloudApps.Desk] = new(CloudApps.Desk, "MatDesk", "Mat", "matdesk", "/img/apps/matdesk.svg", "/img/apps/matdesk-small.svg", "/img/apps/matdesk-256.png", "/img/apps/matdesk-512.png"),
        [CloudApps.Do] = new(CloudApps.Do, "MatDo", "Mat", "matdo", "/img/apps/matdo.svg", "/img/apps/matdo-small.svg", "/img/apps/matdo-256.png", "/img/apps/matdo-512.png"),
        [CloudApps.Biz] = new(CloudApps.Biz, "MatBiz", "Mat", "matbiz", "/img/apps/matbiz.svg", "/img/apps/matbiz-small.svg", "/img/apps/matbiz-256.png", "/img/apps/matbiz-512.png"),

        // the MatBiz of a company on its server: the tile "Geräte" of the overview shows the logo of every app of a computer, a server too
        [CloudApps.MatBizServer] = new(CloudApps.MatBizServer, "MatBiz", "Mat", "matbiz", "/img/apps/matbiz.svg", "/img/apps/matbiz-small.svg", "/img/apps/matbiz-256.png", "/img/apps/matbiz-512.png"),
        // MatDrive and MatFile at home, connected for their bridge
        [CloudApps.MatDriveServer] = new(CloudApps.MatDriveServer, "MatDrive", "Mat", "matdrive", "/img/apps/thixdrive.svg", "/img/apps/thixdrive-small.svg", "/img/apps/thixdrive-256.png", "/img/apps/thixdrive-512.png"),
        [CloudApps.MatFileServer] = new(CloudApps.MatFileServer, "MatFile", "Mat", "matfile", "/img/apps/matfile.svg", "/img/apps/matfile.svg", null, null),
        [CloudApps.Git] = new(CloudApps.Git, "ThixGit", "Thix", "thixgit", "/img/apps/thixgit.svg", "/img/apps/thixgit-small.svg", "/img/apps/thixgit-256.png", "/img/apps/thixgit-512.png"),
        [CloudApps.Shred] = new(CloudApps.Shred, "ThixShred", "Thix", "thixshred", "/img/apps/thixshred.svg", "/img/apps/thixshred-small.svg", "/img/apps/thixshred-256.png", "/img/apps/thixshred-512.png"),
        [CloudApps.Data] = new(CloudApps.Data, "ThixData", "Thix", "thixdata", "/img/apps/thixdata.svg", "/img/apps/thixdata-small.svg", "/img/apps/thixdata-256.png", "/img/apps/thixdata-512.png"),
        [CloudApps.MatGame] = new(CloudApps.MatGame, "MatGame", "Mat", "matgame", "/img/apps/matgame.svg", "/img/apps/matgame.svg", null, null),
        [CloudApps.TapSale] = new(CloudApps.TapSale, "TapSale", "Tap", "tapsale", "/img/apps/tapsale.svg", "/img/apps/tapsale-small.svg", "/img/apps/tapsale-256.png", "/img/apps/tapsale-512.png"),
        [CloudApps.Talk] = new(CloudApps.Talk, "MatTalk", "Mat", "mattalk", "/img/apps/mattalk.svg", "/img/apps/mattalk-small.svg", "/img/apps/mattalk-256.png", "/img/apps/mattalk-512.png"),
        [CloudApps.Pixel] = new(CloudApps.Pixel, "MatPixel", "Mat", "matpixel", "/img/apps/matpixel.svg", "/img/apps/matpixel-small.svg", "/img/apps/matpixel-256.png", "/img/apps/matpixel-512.png"),
        [CloudApps.Family] = new(CloudApps.Family, "MatFamily", "Mat", "matfamily", "/img/apps/matfamily.svg", "/img/apps/matfamily-small.svg", "/img/apps/matfamily-256.png", "/img/apps/matfamily-512.png"),
        [CloudApps.MatMail] = new(CloudApps.MatMail, "MatMail", "Mat", "matmail", "/img/apps/matmail.svg", "/img/apps/matmail-small.svg", "/img/apps/matmail-256.png", "/img/apps/matmail-512.png"),
        [CloudApps.Study] = new(CloudApps.Study, "MatStudy", "Mat", "matstudy", "/img/apps/matstudy.svg", "/img/apps/matstudy-small.svg", "/img/apps/matstudy-256.png", "/img/apps/matstudy-512.png"),
        [CloudApps.Health] = new(CloudApps.Health, "MatHealth", "Mat", "mathealth", "/img/apps/mathealth.svg", "/img/apps/mathealth-small.svg", "/img/apps/mathealth-256.png", "/img/apps/mathealth-512.png"),
    };

    /// <summary>The brand of an app of the contract (MatCloud's own for an app it does not know).</summary>
    public static AppBrand Of(string? appId) => appId is not null && Apps.TryGetValue(appId, out var brand) ? brand : Cloud;

    /// <summary>The brand a page wears: the app whose module the address belongs to, else MatCloud.</summary>
    public static AppBrand ForPath(string? path)
        => CloudModules.All.FirstOrDefault(m => Menu.Under(path ?? "/", m.Home)) is { } module ? Of(module.AppId) : Cloud;
}
