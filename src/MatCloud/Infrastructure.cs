using System.Text.RegularExpressions;
using MatCloud.Core.Business;
using MatCloud.Core.Data;
using MatCloud.Core.Modules;
using MatCloud.Core.Web;
using MatPlatform;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace MatCloud;

/// <summary>Docker <c>HEALTHCHECK</c> without curl: the app asks its own <c>/api/health</c> (the platform contract) and answers with an exit code.</summary>
public static partial class HealthCheck
{
    [GeneratedRegex(@":(\d+)")]
    private static partial Regex PortRegex();

    public static async Task<int> RunAsync()
    {
        var urls = Environment.GetEnvironmentVariable("ASPNETCORE_URLS");
        var match = PortRegex().Match(urls ?? string.Empty);
        var port = match.Success ? match.Groups[1].Value : "4950";

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            var response = await http.GetAsync($"http://localhost:{port}/api/health");
            return response.IsSuccessStatusCode ? 0 : 1;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return 1;
        }
    }
}

public static class Database
{
    /// <summary>
    /// Creates and updates the tables: MatCloud's model (the platform and its own modules, one history), then the own <c>DbContext</c> of every module
    /// that brings one (its schema, its history: <see cref="ICloudModule.DbContexts"/>). The database container may still be starting: try again for a
    /// while before giving up.
    /// </summary>
    public static async Task MigrateWithRetryAsync(WebApplication app)
    {
        const int attempts = 30;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var scope = app.Services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                await db.Database.MigrateAsync();
                await ModuleHost.MigrateModulesAsync(scope.ServiceProvider);
                app.Logger.LogInformation("The database is up to date.");
                return;
            }
            catch (Exception ex) when (attempt < attempts)
            {
                app.Logger.LogWarning("The database is not ready yet (attempt {Attempt}/{Attempts}): {Message}", attempt, attempts, ex.Message);
                await Task.Delay(TimeSpan.FromSeconds(3));
            }
        }
    }

    /// <summary>
    /// A fresh installation that names <c>MATCLOUD_ADMIN_PASSWORD</c> (Mattiverse generates one) gets its administrator at once (user name
    /// <c>MATCLOUD_ADMIN_USER</c>, default <c>admin</c>), so nothing is set up after the install. Without the variable the setup assistant does it;
    /// once there is an account the variable is ignored.
    /// </summary>
    public static async Task SeedAdminAsync(WebApplication app)
    {
        var password = app.Configuration["MATCLOUD_ADMIN_PASSWORD"];
        if (string.IsNullOrEmpty(password))
        {
            return;
        }

        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (!await UserService.NeedsSetupAsync(db))
        {
            return;
        }

        var userName = app.Configuration["MATCLOUD_ADMIN_USER"] is { Length: > 0 } name ? name : "admin";
        var outcome = await UserService.SetupAsync(db, userName, "Administrator", password, password);
        if (outcome.Ok)
        {
            app.Logger.LogInformation("The administrator {UserName} was created from MATCLOUD_ADMIN_PASSWORD.", outcome.Value!.UserName);
        }
        else
        {
            app.Logger.LogWarning("MATCLOUD_ADMIN_PASSWORD was not used: {Problem}", outcome.Error);
        }
    }
}

/// <summary>For <c>dotnet ef migrations add</c>: no database is needed to create a migration; the modules are installed as at start-up.</summary>
public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        InstalledModules.Install();
        var options = new DbContextOptionsBuilder<AppDbContext>();
        AppDatabase.Use(options, "Host=localhost;Port=4952;Database=matcloud;Username=matcloud;Password=matcloud");
        return new(options.Options);
    }
}

/// <summary>Whether the app has an account yet. Without one, every page leads to the setup assistant (not with MatIdentity: it makes the first account).</summary>
public sealed class SetupState
{
    private volatile bool _done;

    public async Task<bool> NeedsSetupAsync(AppDbContext db)
    {
        if (_done)
        {
            return false;
        }

        var needs = await UserService.NeedsSetupAsync(db);
        _done = !needs;
        return needs;
    }

    public void Done() => _done = true;
}

/// <summary>
/// The space of the plan for the uploads in the browser (a module's pages and what they fetch under <c>/live</c>): a POST, PUT or PATCH of a signed-in
/// person larger than <see cref="StorageService.SmallRequestBytes"/> that would not fit is 507 – JSON (<c>{ "message", "field" }</c>) for a fetch under
/// <c>/live</c>, the error page otherwise. The device API weighs its uploads itself (<c>DeviceEndpoints</c>); the account and the administration pass.
/// </summary>
public sealed class StorageGuard(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, CurrentUser current)
    {
        var path = context.Request.Path;
        if (current.Snapshot is { } user && !path.StartsWithSegments("/api") && !path.StartsWithSegments("/Account") && !path.StartsWithSegments("/Admin")
            && await StorageService.UploadProblemAsync(context, user.Id) is { } full)
        {
            context.Response.StatusCode = StatusCodes.Status507InsufficientStorage;
            if (path.StartsWithSegments("/live"))
            {
                await context.Response.WriteAsJsonAsync(new MatCloud.Contract.ApiError(full, "quota"), MatCloud.Contract.CloudContract.Json);
            }

            return;
        }

        await next(context);
    }
}

/// <summary>
/// An app that opens the files of another one (MatOffice) keeps nothing itself, so it would never become one of the person's apps by its data: the first
/// file opened in it (a page of <c>ICloudModule.EditorPages</c>) makes it one, unless they hid it.
/// </summary>
public sealed class OpenedApps(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, CurrentUser current, AppDbContext db)
    {
        await next(context);

        if (HttpMethods.IsGet(context.Request.Method) && context.Response.StatusCode == StatusCodes.Status200OK && current.IsAuthenticated
            && CloudModules.IsEditorPage(context.Request.Path.Value) && CloudModules.ForPath(context.Request.Path.Value) is { } module)
        {
            await AppChoices.OpenedAsync(db, current.Actor, module.AppId);
        }
    }
}

/// <summary>On a fresh database the first visit goes to the setup assistant, which creates the first administrator.</summary>
public sealed class SetupRedirect(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, SetupState state, AppDbContext db, MatPlatformSettings platform)
    {
        var path = context.Request.Path;
        if (!IsOpen(path) && !(platform.IdentityEnabled && !path.StartsWithSegments("/Account/Setup")) && await state.NeedsSetupAsync(db))
        {
            context.Response.Redirect("/Account/Setup");
            return;
        }

        await next(context);
    }

    /// <summary>What a fresh installation answers without the setup assistant: the setup itself, health, the API, the public keys of the store tickets
    /// (<c>/.well-known</c>), the sign-in of MatIdentity and the static files.</summary>
    internal static bool IsOpen(PathString path)
        => path.StartsWithSegments("/Account/Setup") || path.StartsWithSegments("/health") || path.StartsWithSegments("/Error") || path.StartsWithSegments("/api")
           || path.StartsWithSegments("/.well-known") || path.StartsWithSegments("/signin-oidc") || path.StartsWithSegments("/signout-callback-oidc") || path.StartsWithSegments("/signout-backchannel")
           || StaticFiles.IsStatic(path);
}

/// <summary>A person whose password was set by an administrator chooses their own before anything else.</summary>
public sealed class ForcePasswordChange(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, CurrentUser current)
    {
        var path = context.Request.Path;
        if (current.Snapshot is { MustChangePassword: true } && !IsExempt(path))
        {
            context.Response.Redirect("/Account/Security?force=1");
            return;
        }

        await next(context);
    }

    /// <summary>What answers during a forced password change: the account pages, health, the API, the public keys of the store tickets
    /// (<c>/.well-known</c>) and the static files.</summary>
    internal static bool IsExempt(PathString path)
        => path.StartsWithSegments("/Account") || path.StartsWithSegments("/health") || path.StartsWithSegments("/api")
           || path.StartsWithSegments("/.well-known") || StaticFiles.IsStatic(path);
}

/// <summary>
/// Headers every response carries: no inline script or style (the toolkit needs none), nothing from another site, no guessing of types.
/// A page may hold only frames of MatCloud itself, and only MatCloud frames its pages: MatNote shows the open note beside its list, the Drive a PDF in its preview.
/// <c>MAT_FRAME_ANCESTORS</c> (MatPlatform) replaces <c>frame-ancestors</c> when Mattiverse shows MatCloud in its window.
/// </summary>
public sealed class SecurityHeaders(RequestDelegate next)
{
    private const string Policy =
        "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data: blob:; font-src 'self'; connect-src 'self'; worker-src 'self'; manifest-src 'self'; " +
        "frame-src 'self'; object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'self'";

    /// <summary>
    /// The policy of the pages a module names as an editor (<c>ICloudModule.EditorPages</c>, MatOffice's editors): a document carries its fonts, colours and the
    /// place of its shapes and cells as inline styles. Inline styles and fonts as data: there, still never an inline script.
    /// </summary>
    public const string EditorPolicy =
        "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; font-src 'self' data:; connect-src 'self'; worker-src 'self'; manifest-src 'self'; " +
        "frame-src 'self'; object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'self'";

    public Task InvokeAsync(HttpContext context)
    {
        var headers = context.Response.Headers;
        headers["Content-Security-Policy"] = CloudModules.IsEditorPage(context.Request.Path.Value) ? EditorPolicy : Policy;
        headers["X-Content-Type-Options"] = "nosniff";
        headers["X-Frame-Options"] = "SAMEORIGIN";
        headers["Referrer-Policy"] = "same-origin";
        headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), clipboard-write=(self)";
        return next(context);
    }
}

/// <summary>The files of wwwroot (the toolkit, styles, scripts, icons, the PWA files) and of the modules (<c>/_content</c>).</summary>
public static class StaticFiles
{
    public static bool IsStatic(PathString path)
        => path.StartsWithSegments("/matui") || path.StartsWithSegments("/css") || path.StartsWithSegments("/js") || path.StartsWithSegments("/img")
           || path.StartsWithSegments("/_content")
           || path == "/favicon.ico" || path == "/manifest.webmanifest" || path == "/sw.js" || path == "/offline.html" || path == "/robots.txt" || path == "/llms.txt";
}

/// <summary>
/// The housekeeping that runs by itself every hour: ended sessions and old sign-ins of devices go, old tombstones of the general sync go, and every module
/// does its own (the retention of the clips removes what the account no longer keeps, as tombstones, so the devices remove it too).
/// </summary>
public sealed class MaintenanceService(IServiceScopeFactory scopes, ILogger<MaintenanceService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await RunOnceAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "The housekeeping failed; it tries again later.");
                }

                await Task.Delay(TimeSpan.FromHours(1), stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // the app stops
        }
    }

    public async Task RunOnceAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var (sessions, links, tombstones, modules, mails) = await SystemService.CleanUpAsync(db, ct);
        if (sessions + links + tombstones + modules + mails > 0)
        {
            logger.LogInformation("Housekeeping: {Sessions} sessions, {Links} device sign-ins, {Tombstones} old tombstones, {Modules} expired entries and {Mails} old mail records removed.",
                sessions, links, tombstones, modules, mails);
        }
    }
}

/// <summary>
/// Sends the mail spool (<see cref="MailSpooler"/>): woken by a new mail, else every 30 seconds, so a mail that waits for its next attempt goes out on
/// time. A failure of a round is logged and the next round comes as usual.
/// </summary>
public sealed class MailSpoolWorker(IServiceScopeFactory scopes, MailSetup setup, ILogger<MailSpoolWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                    int sent;
                    do
                    {
                        sent = await MailSpooler.DeliverDueAsync(db, setup, ct: stoppingToken);
                        if (sent > 0)
                        {
                            logger.LogInformation("Mail spool: {Count} mails sent.", sent);
                        }
                    }
                    while (sent > 0);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "The mail spool failed; it tries again later.");
                }

                await MailSpooler.WaitAsync(TimeSpan.FromSeconds(30), stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // the app stops
        }
    }
}

/// <summary>A text that is posted empty is an empty string, not <c>null</c>: the properties of the page models are not nullable.</summary>
public sealed class EmptyStringBinderProvider : Microsoft.AspNetCore.Mvc.ModelBinding.IModelBinderProvider
{
    public Microsoft.AspNetCore.Mvc.ModelBinding.IModelBinder? GetBinder(Microsoft.AspNetCore.Mvc.ModelBinding.ModelBinderProviderContext context)
        => context.Metadata.ModelType == typeof(string) ? new EmptyStringBinder() : null;

    private sealed class EmptyStringBinder : Microsoft.AspNetCore.Mvc.ModelBinding.IModelBinder
    {
        public Task BindModelAsync(Microsoft.AspNetCore.Mvc.ModelBinding.ModelBindingContext bindingContext)
        {
            var result = bindingContext.ValueProvider.GetValue(bindingContext.ModelName);
            if (result == Microsoft.AspNetCore.Mvc.ModelBinding.ValueProviderResult.None)
            {
                return Task.CompletedTask;
            }

            bindingContext.ModelState.SetModelValue(bindingContext.ModelName, result);
            bindingContext.Result = Microsoft.AspNetCore.Mvc.ModelBinding.ModelBindingResult.Success(result.FirstValue ?? string.Empty);
            return Task.CompletedTask;
        }
    }
}
