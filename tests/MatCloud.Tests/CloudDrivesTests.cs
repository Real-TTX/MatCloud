using System.Text;
using MatCloud.Contract;
using MatCloud.Core.Business;
using MatCloud.Core.Modules;
using MatCloud.Modules;

namespace MatCloud.Tests;

/// <summary>The Drive for the work of another module (MatCloud.Modules 1.7, <see cref="CloudDrives"/>): who gets it, and the space of the account.</summary>
public sealed class CloudDrivesTests
{
    private const long Anna = 1;
    private const long Gone = 2;
    private const long Off = 3;

    [Fact]
    public async Task Only_an_app_the_Drive_names_gets_the_drive_of_an_active_account_while_both_are_on()
    {
        var host = new FakeHost();
        var drives = host.Drives();

        Assert.NotNull(await drives.OpenAsync(Anna, CloudApps.Note));
        Assert.Equal((Anna, CloudApps.Note), host.Drive.Asked);

        // no grant, also not for the Drive's own app or one whose devices are guests
        Assert.Null(await drives.OpenAsync(Anna, CloudApps.Komma));
        Assert.Null(await drives.OpenAsync(Anna, CloudApps.Drive));
        Assert.Null(await drives.OpenAsync(Anna, CloudApps.Write));
        Assert.Null(await drives.OpenAsync(Anna, string.Empty));

        // an account that is switched off, or none
        Assert.Null(await drives.OpenAsync(Off, CloudApps.Note));
        Assert.Null(await drives.OpenAsync(Gone, CloudApps.Note));

        // the switches of both apps
        host.Switched.Add(CloudApps.Drive);
        Assert.Null(await drives.OpenAsync(Anna, CloudApps.Note));
        host.Switched.Clear();
        host.Switched.Add(CloudApps.Note);
        Assert.Null(await drives.OpenAsync(Anna, CloudApps.Note));
        host.Switched.Clear();
        Assert.NotNull(await drives.OpenAsync(Anna, CloudApps.Note));
    }

    [Fact]
    public async Task What_is_written_is_weighed_against_the_space_of_the_account()
    {
        var host = new FakeHost { IsFull = true };
        var drive = (await host.Drives().OpenAsync(Anna, CloudApps.Note))!;

        // small writes pass, as for the devices
        Assert.True((await drive.CreateFileAsync(null, "a.md", Bytes(), StorageService.SmallRequestBytes)).Ok);
        Assert.True((await drive.WriteAsync(5, "\"1\"", Bytes(), 10)).Ok);
        Assert.Equal(2, host.Drive.Writes);

        Assert.Equal(CloudDriveFailure.Full, (await drive.CreateFileAsync(null, "b.md", Bytes(), StorageService.SmallRequestBytes + 1)).Failure);
        Assert.Equal(CloudDriveFailure.Full, (await drive.WriteAsync(5, "\"1\"", Bytes(), StorageService.SmallRequestBytes + 1)).Failure);
        Assert.Equal(2, host.Drive.Writes);

        // what takes no space works in a full one
        Assert.True((await drive.CreateFolderAsync(null, "x")).Ok);
        Assert.True((await drive.TrashAsync(5)).Ok);
        Assert.Equal(CloudDriveFailure.None, await drive.DeleteAsync(5));

        host.IsFull = false;
        Assert.True((await drive.CreateFileAsync(null, "b.md", Bytes(), StorageService.SmallRequestBytes + 1)).Ok);
    }

    private static MemoryStream Bytes() => new(Encoding.UTF8.GetBytes("x"));

    private sealed class FakeHost : ICloudAppSwitch, ICloudAccounts, ICloudStorage
    {
        public HashSet<string> Switched { get; } = [];

        public bool IsFull { get; set; }

        public FakeDrive Drive { get; } = new();

        public CloudDrives Drives() => new([new FakeModule(Drive)], new NoServices(), this, this, this);

        public Task<bool> IsEnabledAsync(string appId, CancellationToken ct = default) => Task.FromResult(!Switched.Contains(appId));

        public string SwitchedOffText(string appId) => "aus";

        public Actor? Current => null;

        public Task<CloudAccount?> FindAsync(long id, CancellationToken ct = default)
            => Task.FromResult(id == Gone ? null : new CloudAccount(id, "x", "X", false, id != Off));

        public Task<IReadOnlyDictionary<long, CloudAccount>> FindManyAsync(IEnumerable<long> ids, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<CloudAccount?> FindBySignInNameAsync(string signInName, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<CloudAccount?> FindToShareWithAsync(string typed, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<CloudStorage> OfAsync(long userId, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<string?> ProblemAsync(long userId, long bytes, CancellationToken ct = default) => Task.FromResult(IsFull ? "voll" : null);
    }

    private sealed class NoServices : IServiceProvider
    {
        public object? GetService(Type serviceType) => null;
    }

    private sealed class FakeDrive : ICloudDrive
    {
        public (long, string) Asked { get; set; }

        public int Writes { get; private set; }

        private static Task<CloudDriveAnswer> Done() => Task.FromResult(CloudDriveAnswer.Success(new CloudDriveItem(5, null, false, "a.md")));

        private Task<CloudDriveAnswer> Written()
        {
            Writes++;
            return Done();
        }

        public Task<CloudDriveItem?> FindAsync(long id, CancellationToken ct = default) => Task.FromResult<CloudDriveItem?>(null);

        public Task<IReadOnlyList<CloudDriveItem>?> ListAsync(long? folderId, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<CloudDriveItem>?>([]);

        public Task<Stream?> OpenReadAsync(long id, CancellationToken ct = default) => Task.FromResult<Stream?>(null);

        public Task<CloudDriveChanges> ChangesAsync(string cursor, CancellationToken ct = default) => Task.FromResult(new CloudDriveChanges("0", [], false, false));

        public Task<bool> WaitAsync(string cursor, TimeSpan timeout, CancellationToken ct = default) => Task.FromResult(false);

        public Task<CloudDriveAnswer> CreateFolderAsync(long? parentId, string name, CancellationToken ct = default) => Done();

        public Task<CloudDriveAnswer> CreateFileAsync(long? parentId, string name, Stream content, long size, CancellationToken ct = default) => Written();

        public Task<CloudDriveAnswer> WriteAsync(long id, string etag, Stream content, long size, CancellationToken ct = default) => Written();

        public Task<CloudDriveAnswer> RenameAsync(long id, string name, CancellationToken ct = default) => Done();

        public Task<CloudDriveAnswer> MoveAsync(long id, long? parentId, CancellationToken ct = default) => Done();

        public Task<CloudDriveAnswer> TrashAsync(long id, CancellationToken ct = default) => Done();

        public Task<CloudDriveAnswer> RestoreAsync(long id, CancellationToken ct = default) => Done();

        public Task<CloudDriveFailure> DeleteAsync(long id, CancellationToken ct = default) => Task.FromResult(CloudDriveFailure.None);
    }

    private sealed class FakeModule(FakeDrive drive) : ICloudModule
    {
        public string AppId => CloudApps.Drive;

        public string Home => "/Drive";

        public string Icon => "folder";

        public string MenuTitle => "Test";

        public string MenuPartial => "_TestMenu";

        public IReadOnlyList<string> GuestApps => [CloudApps.Write];

        public IReadOnlyList<string> DriveApps => [CloudApps.Note];

        public ICloudDrive? DriveOf(IServiceProvider services, CloudAccount account, string app)
        {
            drive.Asked = (account.Id, app);
            return drive;
        }

        public void AddServices(Microsoft.Extensions.DependencyInjection.IServiceCollection services)
        {
        }

        public void MapEndpoints(Microsoft.AspNetCore.Routing.IEndpointRouteBuilder routes)
        {
        }

        public Task<int> MaintainAsync(IServiceProvider services, CancellationToken ct) => Task.FromResult(0);

        public Task DeleteDataAsync(IServiceProvider services, long userId, CancellationToken ct) => Task.CompletedTask;

        public Task<AppUsage> UsageAsync(IServiceProvider services, long userId, CancellationToken ct) => Task.FromResult(AppUsage.None);

        public Task<AppUsage> TotalUsageAsync(IServiceProvider services, CancellationToken ct) => Task.FromResult(AppUsage.None);
    }
}
