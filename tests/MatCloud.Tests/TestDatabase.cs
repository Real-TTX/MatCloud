using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using MatCloud.Core.Modules;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using SkiaSharp;
using ThixClip.Web.Business;
using MatCloud.Core.Business;
using MatCloud.Core.Data;
using MatCloud.Contract;
using MatCloud.Contract.Clip;

namespace MatCloud.Tests;

/// <summary>A test that needs PostgreSQL: it runs when <c>MATCLOUD_TEST_DB</c> names a server (a connection string with the right to create databases), else it is skipped.</summary>
public sealed class DbFactAttribute : FactAttribute
{
    public DbFactAttribute()
    {
        if (TestDatabase.Admin is null)
        {
            Skip = "MATCLOUD_TEST_DB is not set (a PostgreSQL connection string with the right to create databases).";
        }
    }
}

/// <summary>A database of its own for one test, migrated like the real one (so the migrations are tested too), dropped afterwards.</summary>
public sealed class TestDatabase : IAsyncDisposable
{
    private readonly string _name = "matcloud_t_" + Guid.NewGuid().ToString("N")[..12];

    private TestDatabase()
    {
    }

    public static string? Admin => Environment.GetEnvironmentVariable("MATCLOUD_TEST_DB");

    public string ConnectionString { get; private set; } = string.Empty;

    public AppDbContext Db { get; private set; } = null!;

    /// <summary>Migrated only up to an older migration: the model of today has columns the tables do not have yet.</summary>
    private bool _old;

    /// <param name="upTo">Migrate only up to this migration of MatCloud's (an installation of before); null: all of them.</param>
    public static async Task<TestDatabase> CreateAsync(string? upTo = null)
    {
        AppService.Forget();
        var test = new TestDatabase();
        await using (var admin = new NpgsqlConnection(Admin))
        {
            await admin.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{test._name}\"", admin);
            await create.ExecuteNonQueryAsync();
        }

        test.ConnectionString = new NpgsqlConnectionStringBuilder(Admin) { Database = test._name, Timeout = 30 }.ConnectionString;
        test.Db = test.NewContext();
        test._old = upTo is not null;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await test.Db.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>().MigrateAsync(upTo);
                if (upTo is null)
                {
                    // then the own DbContext of every module from a product (its schema, its history), as the start of the app does
                    using var scope = test.ModuleServices.CreateScope();
                    await ModuleHost.MigrateModulesAsync(scope.ServiceProvider);
                }

                return test;
            }
            catch (NpgsqlException) when (attempt < 3)
            {
                // a server that has just created the database may refuse the first connection for a moment
                NpgsqlConnection.ClearAllPools();
                await Task.Delay(1000);
            }
        }
    }

    /// <summary>A second context on the same database (another request, another device).</summary>
    /// <remarks>
    /// Like the context of a request in the running app, it has a scope of the modules' services: a module from a product's repository finds its own
    /// <c>DbContext</c> there when the platform asks it for usage or erasure (<c>ModuleHost.ServicesFor</c>).
    /// </remarks>
    public AppDbContext NewContext()
    {
        var scope = ModuleServices.CreateScope();
        _scopes.Add(scope);
        return new((DbContextOptions<AppDbContext>)AppDatabase.Use(new DbContextOptionsBuilder<AppDbContext>(), ConnectionString).Options, null, scope.ServiceProvider);
    }

    private readonly List<IServiceScope> _scopes = [];

    private ServiceProvider? _moduleServices;

    /// <summary>The host services of the SDK and every module's own services on this database, as Program registers them.</summary>
    private ServiceProvider ModuleServices => _moduleServices ??= BuildModuleServices();

    private ServiceProvider BuildModuleServices()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHttpContextAccessor();
        services.AddDbContext<AppDbContext>(o => AppDatabase.Use(o, ConnectionString));
        var data = TempFolders.Create("matcloud-test-");
        services.AddSingleton(new BackupStore(data));   // ICloudStorage counts the backups too (TapSale asks it for the room of a picture)
        services.AddModuleHost(ConnectionString, data);
        foreach (var module in MatCloud.Core.Modules.CloudModules.All)
        {
            module.AddServices(services);
        }

        return services.BuildServiceProvider();
    }

    public async Task ExecuteAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>One number from the database (tables a module keeps in its own schema, which MatCloud's model does not know).</summary>
    public async Task<long> ScalarAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return Convert.ToInt64(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }

    public async Task<User> AddUserAsync(string name, bool admin = false, string password = "secret-password")
    {
        var user = new User { UserName = name.ToLowerInvariant(), DisplayName = name, IsAdmin = admin };
        user.PasswordHash = Passwords.Hash(user, password);
        if (_old)
        {
            // only the columns every installation has had
            await using var connection = new NpgsqlConnection(ConnectionString);
            await connection.OpenAsync();
            await using var insert = new NpgsqlCommand("""
                INSERT INTO "User" ("UserName", "DisplayName", "PasswordHash", "IsAdmin", "IsActive", "MustChangePassword", "Theme", "FailedLogins",
                                    "CreateDate", "UpdateDate", "UpdateState")
                VALUES (@name, @display, @hash, @admin, TRUE, FALSE, 'system', 0, now(), now(), 1) RETURNING "Id"
                """, connection);
            insert.Parameters.AddWithValue("name", user.UserName);
            insert.Parameters.AddWithValue("display", user.DisplayName);
            insert.Parameters.AddWithValue("hash", user.PasswordHash);
            insert.Parameters.AddWithValue("admin", admin);
            user.Id = Convert.ToInt64(await insert.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
            return user;
        }

        Db.Users.Add(user);
        await Db.SaveChangesAsync();
        return user;
    }

    public async ValueTask DisposeAsync()
    {
        await Db.DisposeAsync();
        foreach (var scope in _scopes)
        {
            scope.Dispose();
        }

        if (_moduleServices is not null)
        {
            await _moduleServices.DisposeAsync();
        }

        NpgsqlConnection.ClearAllPools();
        await using var admin = new NpgsqlConnection(Admin);
        await admin.OpenAsync();
        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_name}\" WITH (FORCE)", admin);
        await drop.ExecuteNonQueryAsync();
    }
}

/// <summary>Clips and pictures for the tests.</summary>
public static class Samples
{
    public static ClipDto Text(string text, DateTimeOffset? at = null, Guid? syncId = null, bool deleted = false, bool favorite = false)
    {
        var when = at ?? DateTimeOffset.UtcNow.AddMinutes(-1);
        return new ClipDto
        {
            SyncId = syncId ?? Guid.NewGuid(),
            Kind = ClipContent.KindOfText(text),
            Text = text,
            ContentHash = ClipContent.HashText(text),
            CreatedAt = when,
            CopiedAt = when,
            UpdatedAt = when,
            IsDeleted = deleted,
            IsFavorite = favorite,
            Source = "Test-PC",
        };
    }

    public static ClipDto Image(byte[] png, DateTimeOffset? at = null, Guid? syncId = null, string? ocr = null)
    {
        var when = at ?? DateTimeOffset.UtcNow.AddMinutes(-1);
        return new ClipDto
        {
            SyncId = syncId ?? Guid.NewGuid(),
            Kind = ClipKind.Image,
            OcrText = ocr,
            ContentHash = ClipContent.HashBytes(png),
            CreatedAt = when,
            CopiedAt = when,
            UpdatedAt = when,
            Source = "Test-PC",
        };
    }

    /// <summary>A picture in a format: a gradient with a square, so that it is not empty.</summary>
    public static byte[] Picture(int width, int height, SKEncodedImageFormat format = SKEncodedImageFormat.Png)
    {
        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(new SKColor(0x2F, 0x6F, 0xED));
            using var paint = new SKPaint { Color = SKColors.White };
            canvas.DrawRect(width / 4f, height / 4f, width / 2f, height / 2f, paint);
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, 90);
        return data.ToArray();
    }
}
