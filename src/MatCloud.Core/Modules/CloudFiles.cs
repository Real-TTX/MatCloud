using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace MatCloud.Core.Modules;

/// <summary>
/// The host's side of files one module offers and another opens (MatCloud.Modules 1.3, docs/OFFICE-IN-MATCLOUD.md): the rules of a
/// <see cref="FileHandler"/>, the choice of the handlers for a file, and <see cref="ICloudFiles"/> on the installed modules. No module reaches another:
/// a handler asks this service, this service asks the offering module's <see cref="ICloudFileSource"/>.
/// </summary>
public static class CloudFiles
{
    /// <summary>The purpose of the tokens in <c>?file=</c> (Data Protection).</summary>
    public const string TokenPurpose = "MatCloud.Files.Open";

    /// <summary>How long a token of <see cref="ICloudFiles.OpenUrlAsync"/> opens its file.</summary>
    public static readonly TimeSpan TokenLifetime = TimeSpan.FromHours(12);

    /// <summary>The most files one <see cref="ICloudFiles.FilesAsync"/> answers (since 1.6).</summary>
    public const int MaxFiles = 100;

    /// <summary>What is wrong with the file handlers of a module (empty: nothing).</summary>
    public static IReadOnlyList<string> Problems(ICloudModule module)
    {
        var name = module.GetType().FullName ?? module.GetType().Name;
        var problems = new List<string>();
        foreach (var handler in module.FileHandlers)
        {
            var label = $"{name}: the file handler '{handler.Id}'";
            if (!handler.Id.StartsWith(module.AppId + ".", StringComparison.Ordinal) || handler.Id.Length <= module.AppId.Length + 1)
            {
                problems.Add($"{label} must be named '{module.AppId}.<name>'.");
            }

            if (string.IsNullOrWhiteSpace(handler.Label))
            {
                problems.Add($"{label} has no label.");
            }

            if (handler.Extensions.Count == 0)
            {
                problems.Add($"{label} opens no extension.");
            }

            foreach (var extension in handler.Extensions.Where(e => e.Length == 0 || e != e.ToLowerInvariant() || e.Contains('.') || e.Any(char.IsWhiteSpace)))
            {
                problems.Add($"{label}: '{extension}' is no extension (lower case, without the dot).");
            }

            if (!handler.Can(FileAction.View))
            {
                problems.Add($"{label} cannot view its files (FileAction.View).");
            }

            if (!Web.Menu.Under(handler.OpenPath, module.Home) || handler.OpenPath.Contains('?') || handler.OpenPath.Contains("..", StringComparison.Ordinal)
                || handler.OpenPath.Contains("//", StringComparison.Ordinal))
            {
                problems.Add($"{label}: '{handler.OpenPath}' is no page of the module (a path under {module.Home}, no query).");
            }

            if (handler.Can(FileAction.Create)
                && (string.IsNullOrWhiteSpace(handler.NewLabel) || handler.NewExtension is null || !handler.Extensions.Contains(handler.NewExtension, StringComparer.Ordinal)))
            {
                problems.Add($"{label} makes new files: it needs a NewLabel and a NewExtension among its extensions.");
            }
        }

        problems.AddRange(module.FileHandlers.GroupBy(h => h.Id, StringComparer.Ordinal).Where(g => g.Count() > 1)
            .Select(g => $"{name}: two file handlers '{g.Key}'."));
        return problems;
    }

    /// <summary>The handlers of <paramref name="modules"/> that open <paramref name="fileName"/> and can do <paramref name="action"/>, the default first.</summary>
    public static IReadOnlyList<(ICloudModule Module, FileHandler Handler)> Choose(IEnumerable<ICloudModule> modules, string fileName, FileAction action)
        => [.. modules.SelectMany((module, order) => module.FileHandlers.Select(handler => (module, handler, order)))
            .Where(x => x.handler.Opens(fileName) && x.handler.Can(action))
            .OrderByDescending(x => x.handler.Rank).ThenBy(x => x.order)
            .Select(x => (x.module, x.handler))];

    /// <summary>The <see cref="ICloudFiles"/> of a request (scoped).</summary>
    public sealed class Host : ICloudFiles
    {
        private readonly IReadOnlyList<ICloudModule> _modules;
        private readonly IServiceProvider _services;
        private readonly ICloudAppSwitch _apps;
        private readonly ITimeLimitedDataProtector _protector;

        public Host(IServiceProvider services, ICloudAppSwitch apps, IDataProtectionProvider protection)
            : this(CloudModules.All, services, apps, protection)
        {
        }

        /// <summary>On other modules than the installed ones (the tests).</summary>
        public Host(IReadOnlyList<ICloudModule> modules, IServiceProvider services, ICloudAppSwitch apps, IDataProtectionProvider protection)
        {
            _modules = modules;
            _services = services;
            _apps = apps;
            _protector = protection.CreateProtector(TokenPurpose).ToTimeLimitedDataProtector();
        }

        public async Task<IReadOnlyList<FileHandler>> HandlersForAsync(string fileName, FileAction action = FileAction.View, CancellationToken ct = default)
            => [.. (await OnAsync(Choose(_modules, fileName, action), ct)).Select(x => x.Handler)];

        public async Task<IReadOnlyList<FileHandler>> CreatorsAsync(CancellationToken ct = default)
            => [.. (await OnAsync(_modules.SelectMany(m => m.FileHandlers.Where(h => h.Can(FileAction.Create)).Select(h => (m, h))), ct)).Select(x => x.Handler)];

        public async Task<string?> OpenUrlAsync(Actor actor, CloudFileRef file, string fileName, string? handlerId = null, CancellationToken ct = default)
        {
            RequireBrowser(actor);
            var handlers = await OnAsync(Choose(_modules, fileName, FileAction.View), ct);
            var (_, handler) = handlers.FirstOrDefault(x => handlerId is null || x.Handler.Id == handlerId);
            if (handler is null)
            {
                return null;
            }

            var token = _protector.Protect(string.Join('\n', actor.UserId, handler.Id, file.Source, file.Id), TokenLifetime);
            return $"{handler.OpenPath}?file={Uri.EscapeDataString(token)}";
        }

        public CloudFileRef? Resolve(string? token, Actor actor, string app)
        {
            if (string.IsNullOrEmpty(token) || actor.DeviceId is not null)
            {
                return null;
            }

            string payload;
            try
            {
                payload = _protector.Unprotect(token, out _);
            }
            catch (CryptographicException)
            {
                return null;
            }

            var parts = payload.Split('\n', 4);
            if (parts.Length != 4 || parts[0] != actor.UserId.ToString(System.Globalization.CultureInfo.InvariantCulture))
            {
                return null;
            }

            var owner = _modules.FirstOrDefault(m => m.FileHandlers.Any(h => h.Id == parts[1]));
            return owner?.AppId == app ? new CloudFileRef(parts[2], parts[3]) : null;
        }

        public async Task<CloudFileInfo?> InfoAsync(Actor actor, CloudFileRef file, CancellationToken ct = default)
            => await SourceAsync(actor, file, ct) is { } source ? await source.InfoAsync(actor, file.Id, ct) : null;

        public async Task<Stream?> OpenReadAsync(Actor actor, CloudFileRef file, CancellationToken ct = default)
            => await SourceAsync(actor, file, ct) is { } source ? await source.OpenReadAsync(actor, file.Id, ct) : null;

        public async Task<CloudFileSave> SaveAsync(Actor actor, CloudFileRef file, Stream content, string ifMatch, string app, CancellationToken ct = default)
            => await SourceAsync(actor, file, ct) is { } source ? await source.SaveAsync(actor, file.Id, content, ifMatch, app, ct) : CloudFileSave.Missing();

        public async Task<CloudFileSave> CreateAsync(Actor actor, CloudFileRef nextTo, string name, Stream content, string app, CancellationToken ct = default)
            => await SourceAsync(actor, nextTo, ct) is { } source ? await source.CreateAsync(actor, nextTo.Id, name, content, app, ct) : CloudFileSave.Missing();

        public async Task<IReadOnlyList<CloudFileEntry>> FilesAsync(Actor actor, CloudFileQuery query, CancellationToken ct = default)
        {
            RequireBrowser(actor);
            var clean = Clean(query);
            if (clean.Extensions.Count == 0)
            {
                return [];
            }

            var found = new List<CloudFileEntry>();
            await foreach (var source in SourcesAsync(ct))
            {
                found.AddRange((await source.FilesAsync(actor, clean, ct)).Where(e => clean.Extensions.Contains(CloudFileNames.Extension(e.Name))));
            }

            return [.. found.OrderByDescending(e => e.LastUsed).ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).Take(clean.Limit)];
        }

        public async Task<CloudFilePlace?> HomeAsync(Actor actor, CancellationToken ct = default)
        {
            RequireBrowser(actor);
            await foreach (var source in SourcesAsync(ct))
            {
                if (await source.HomeAsync(actor, ct) is { } home)
                {
                    return home;
                }
            }

            return null;
        }

        /// <summary>The query as a source gets it: the extensions lower case without a dot and once each, the search trimmed (null when empty), 1 to 100.</summary>
        public static CloudFileQuery Clean(CloudFileQuery query)
        {
            string[] extensions = [.. (query.Extensions ?? []).Select(e => (e ?? string.Empty).Trim().TrimStart('.').ToLowerInvariant())
                .Where(e => e.Length > 0).Distinct(StringComparer.Ordinal)];
            var search = string.IsNullOrWhiteSpace(query.Search) ? null : query.Search.Trim();
            return new CloudFileQuery(extensions, search, Math.Clamp(query.Limit, 1, MaxFiles));
        }

        /// <summary>The sources of the modules whose app is on, in the order of the modules.</summary>
        private async IAsyncEnumerable<ICloudFileSource> SourcesAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            foreach (var module in _modules)
            {
                if (module.FileSource(_services) is { } source && await _apps.IsEnabledAsync(module.AppId, ct))
                {
                    yield return source;
                }
            }
        }

        private async Task<ICloudFileSource?> SourceAsync(Actor actor, CloudFileRef file, CancellationToken ct)
        {
            RequireBrowser(actor);
            var module = _modules.FirstOrDefault(m => m.AppId == file.Source);
            if (module is null || !await _apps.IsEnabledAsync(module.AppId, ct))
            {
                return null;
            }

            return module.FileSource(_services);
        }

        private async Task<List<(ICloudModule Module, FileHandler Handler)>> OnAsync(IEnumerable<(ICloudModule Module, FileHandler Handler)> handlers,
            CancellationToken ct)
        {
            var on = new Dictionary<string, bool>(StringComparer.Ordinal);
            var result = new List<(ICloudModule, FileHandler)>();
            foreach (var (module, handler) in handlers)
            {
                if (!on.TryGetValue(module.AppId, out var enabled))
                {
                    on[module.AppId] = enabled = await _apps.IsEnabledAsync(module.AppId, ct);
                }

                if (enabled)
                {
                    result.Add((module, handler));
                }
            }

            return result;
        }

        private static void RequireBrowser(Actor actor)
        {
            if (actor.DeviceId is not null)
            {
                throw new NotAllowedException("Dateien anderer Apps öffnet nur der Browser.");
            }
        }
    }
}
