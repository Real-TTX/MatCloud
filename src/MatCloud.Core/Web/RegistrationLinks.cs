using MatCloud.Core.Api;
using MatCloud.Core.Business;
using MatCloud.Core.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace MatCloud.Core.Web;

/// <summary>What the pages of the registration hand to <see cref="RegistrationService"/>: the mail server, the protector of the links, the address of this cloud.</summary>
public static class RegistrationLinks
{
    public static ITimeLimitedDataProtector Protector(HttpContext http)
        => http.RequestServices.GetRequiredService<IDataProtectionProvider>().CreateProtector(RegistrationService.LinkPurpose).ToTimeLimitedDataProtector();

    public static async Task<RegistrationContext> ContextAsync(HttpContext http, AppDbContext db)
        => new(http.RequestServices.GetRequiredService<MailSetup>(), Protector(http), await DeviceEndpoints.BaseUrlAsync(http, db));
}
