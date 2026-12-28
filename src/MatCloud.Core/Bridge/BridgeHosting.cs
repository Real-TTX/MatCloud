using MatCloud.Core.Business;
using MatCloud.Core.Data;

namespace MatCloud.Core.Bridging;

/// <summary>What the host needs for the bridges.</summary>
public static class BridgeHosting
{
    /// <summary>
    /// The services of the bridges. Call it before <c>AddMatPlatform</c>: the filter registered first stands first in the pipeline
    /// (<see cref="BridgeStartupFilter"/>).
    /// </summary>
    public static void AddBridges(this WebApplicationBuilder builder)
    {
        builder.Services.AddSingleton(new BridgeSettings(builder.Configuration[BridgeSettings.DomainVariable],
            builder.Configuration[MatPlatform.MatPlatformSettings.PublicUrlVariable]));
        builder.Services.AddSingleton<BridgeRegistry>();
        builder.Services.AddSingleton<BridgeVisitors>();
        builder.Services.AddSingleton<IStartupFilter, BridgeStartupFilter>();
        builder.Services.AddHostedService<BridgeWatch>();
        builder.Services.AddHttpForwarder();

        // the forwarder logs the address of every request with its path: what visitors open is nobody's business
        builder.Logging.AddFilter("Yarp", LogLevel.None);
    }

    /// <summary>
    /// Reads the own address of MatCloud from the database before the first request: until it is known no host is a bridge, and one that is must not reach MatCloud.
    /// </summary>
    public static async Task LoadBridgesAsync(this WebApplication app)
    {
        var settings = app.Services.GetRequiredService<BridgeSettings>();
        if (settings.Enabled)
        {
            using var scope = app.Services.CreateScope();
            settings.SetOwnAddress(await SystemService.PublicUrlAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>()));
        }
    }

    /// <summary>Directly behind UseForwardedHeaders: the hosts below the bridge domain go no further. Then the WebSockets of the tunnels.</summary>
    public static void UseBridges(this IApplicationBuilder app)
    {
        if (!app.ApplicationServices.GetRequiredService<BridgeSettings>().Enabled)
        {
            return;
        }

        app.UseMiddleware<BridgeEdge>();
        app.UseWebSockets();
    }
}
