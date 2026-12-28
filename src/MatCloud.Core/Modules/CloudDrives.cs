using MatCloud.Core.Business;

namespace MatCloud.Core.Modules;

/// <summary>
/// The host's side of the Drive for the work of another module (MatCloud.Modules 1.7, docs/MODULES.md): the module that offers its drive names the apps it lets in
/// (<see cref="ICloudModule.DriveApps"/>), the host asks the switches of both apps and the account, and weighs what is written against the space of the account's plan –
/// the same rule as for an upload of a device (<see cref="StorageService.SmallRequestBytes"/>).
/// </summary>
public sealed class CloudDrives(IReadOnlyList<ICloudModule> modules, IServiceProvider services, ICloudAppSwitch apps, ICloudAccounts accounts, ICloudStorage storage) : ICloudDrives
{
    public async Task<ICloudDrive?> OpenAsync(long userId, string app, CancellationToken ct = default)
    {
        foreach (var module in modules.Where(m => m.DriveApps.Contains(app, StringComparer.Ordinal)))
        {
            if (await apps.IsEnabledAsync(module.AppId, ct) && await apps.IsEnabledAsync(app, ct)
                && await accounts.FindAsync(userId, ct) is { IsActive: true } account && module.DriveOf(services, account, app) is { } drive)
            {
                return new Weighed(drive, storage, userId);
            }
        }

        return null;
    }

    private sealed class Weighed(ICloudDrive drive, ICloudStorage storage, long userId) : ICloudDrive
    {
        public Task<CloudDriveItem?> FindAsync(long id, CancellationToken ct = default) => drive.FindAsync(id, ct);

        public Task<IReadOnlyList<CloudDriveItem>?> ListAsync(long? folderId, CancellationToken ct = default) => drive.ListAsync(folderId, ct);

        public Task<Stream?> OpenReadAsync(long id, CancellationToken ct = default) => drive.OpenReadAsync(id, ct);

        public Task<CloudDriveChanges> ChangesAsync(string cursor, CancellationToken ct = default) => drive.ChangesAsync(cursor, ct);

        public Task<bool> WaitAsync(string cursor, TimeSpan timeout, CancellationToken ct = default) => drive.WaitAsync(cursor, timeout, ct);

        public Task<CloudDriveAnswer> CreateFolderAsync(long? parentId, string name, CancellationToken ct = default) => drive.CreateFolderAsync(parentId, name, ct);

        public async Task<CloudDriveAnswer> CreateFileAsync(long? parentId, string name, Stream content, long size, CancellationToken ct = default)
            => await FitsAsync(size, ct) ? await drive.CreateFileAsync(parentId, name, content, size, ct) : CloudDriveAnswer.Fail(CloudDriveFailure.Full);

        public async Task<CloudDriveAnswer> WriteAsync(long id, string etag, Stream content, long size, CancellationToken ct = default)
            => await FitsAsync(size, ct) ? await drive.WriteAsync(id, etag, content, size, ct) : CloudDriveAnswer.Fail(CloudDriveFailure.Full);

        public Task<CloudDriveAnswer> RenameAsync(long id, string name, CancellationToken ct = default) => drive.RenameAsync(id, name, ct);

        public Task<CloudDriveAnswer> MoveAsync(long id, long? parentId, CancellationToken ct = default) => drive.MoveAsync(id, parentId, ct);

        public Task<CloudDriveAnswer> TrashAsync(long id, CancellationToken ct = default) => drive.TrashAsync(id, ct);

        public Task<CloudDriveAnswer> RestoreAsync(long id, CancellationToken ct = default) => drive.RestoreAsync(id, ct);

        public Task<CloudDriveFailure> DeleteAsync(long id, CancellationToken ct = default) => drive.DeleteAsync(id, ct);

        private async Task<bool> FitsAsync(long size, CancellationToken ct)
            => size <= StorageService.SmallRequestBytes || await storage.ProblemAsync(userId, size, ct) is null;
    }
}
