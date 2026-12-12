using MatCloud.Apps.Do.Business;
using MatCloud.Core.Api;
using MatCloud.Core.Business;
using MatCloud.Core.Data;
using MatCloud.Core.Web;
using Microsoft.AspNetCore.Antiforgery;

namespace MatCloud.Apps.Do.Api;

/// <summary>
/// What the pages of MatDo fetch with the cookie of the browser (401 without a session, never the sign-in page): the long poll of the live lists and what
/// the quick add reads from a text while it is typed (the chips under the field; the anti-forgery token of the page in the header
/// <c>RequestVerificationToken</c>).
/// </summary>
public static class DoEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        var live = app.MapGroup("/live/do").RequireAuthorization();
        live.MapGet("/revision", async (HttpContext http, AppDbContext db, CurrentUser me, long? since, int? timeout) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            try
            {
                var latest = await DoBook.WaitAsync(db, me.Actor, since ?? 0, DeviceEndpoints.WaitTime(timeout), http.RequestAborted);
                return Results.Json(new { latest });
            }
            catch (OperationCanceledException) when (http.RequestAborted.IsCancellationRequested)
            {
                return Results.Empty;
            }
            catch (NotAllowedException)
            {
                return Results.Forbid();
            }
        });

        live.MapPost("/parse", async (HttpContext http, AppDbContext db, CurrentUser me, IAntiforgery antiforgery) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            if (!await antiforgery.IsRequestValidAsync(http))
            {
                return Results.BadRequest();
            }

            var form = await http.Request.ReadFormAsync(http.RequestAborted);
            var text = form["text"].ToString();
            if (text.Length > 2000)
            {
                text = text[..2000];
            }

            try
            {
                var now = DoClock.Now;
                var preview = await DoBook.PreviewAsync(db, me.Actor, text, DateOnly.FromDateTime(now.DateTime), TimeOnly.FromDateTime(now.DateTime), http.RequestAborted);
                return Results.Json(new
                {
                    title = preview.Title,
                    chips = preview.Chips.Select(c => new { kind = c.Kind, icon = c.Icon, text = c.Text }),
                    marks = preview.Tokens.Select(t => new { kind = t.Kind.ToString().ToLowerInvariant(), start = t.Start, length = t.Length }),
                });
            }
            catch (NotAllowedException)
            {
                return Results.Forbid();
            }
        }).DisableAntiforgery();
    }
}
