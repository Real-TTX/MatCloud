using MatCloud.Core.Business;
using MatCloud.Core.Data;

namespace MatCloud.Core.Web;

/// <summary>
/// What every page of MatCloud behind the sign-in needs beside MatUi's <see cref="UiPageModel"/> (the messages after a redirect, the way back, the error of
/// a field): the person (as the business layer knows them) and the database context to hand to the business layer (a page never queries it itself).
/// </summary>
public abstract class AppPageModel : UiPageModel
{
    protected AppDbContext Db => HttpContext.RequestServices.GetRequiredService<AppDbContext>();

    protected CurrentUser Me => HttpContext.RequestServices.GetRequiredService<CurrentUser>();

    protected Actor Actor => Me.Actor;
}
