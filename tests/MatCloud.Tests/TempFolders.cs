using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

[assembly: Xunit.TestFramework("MatCloud.Tests.CleaningTestFramework", "MatCloud.Tests")]

namespace MatCloud.Tests;

/// <summary>
/// The temporary folders of the tests (the data folder of an app in memory, a store of the Drive, the keys of Data Protection): every folder is made here and
/// deleted when the test run ends – also after a failed test, whatever still holds a file in it. A run that was killed leaves its folders behind; the next run
/// deletes those of the prefix <c>matcloud-</c> that are older than a day (never younger ones: another run may be using them right now).
/// </summary>
internal static class TempFolders
{
    /// <summary>Folders of an earlier run older than this are deleted at the start of a run.</summary>
    public static readonly TimeSpan Stale = TimeSpan.FromDays(1);

    private const string Prefix = "matcloud-";

    private static readonly ConcurrentDictionary<string, byte> Made = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A new empty folder in the temporary folder (<paramref name="prefix"/> starts with <c>matcloud-</c>), deleted at the end of the run.</summary>
    public static string Create(string prefix)
    {
        if (!prefix.StartsWith(Prefix, StringComparison.Ordinal))
        {
            throw new ArgumentException($"A temporary folder of the tests starts with '{Prefix}'.", nameof(prefix));
        }

        var path = Directory.CreateTempSubdirectory(prefix).FullName;
        Made[path] = 0;
        return path;
    }

    /// <summary>A folder made elsewhere (a path of its own in the temporary folder), deleted at the end of the run like the others.</summary>
    public static string Track(string path)
    {
        Made[Path.GetFullPath(path)] = 0;
        return path;
    }

    /// <summary>Deletes a folder now, quietly: a file that is still open does not fail the test (the end of the run tries again).</summary>
    public static void Delete(string path)
    {
        if (TryDelete(path))
        {
            Made.TryRemove(path, out _);
        }
    }

    [ModuleInitializer]
    internal static void Start()
    {
        AppDomain.CurrentDomain.ProcessExit += (_, _) => DeleteAll();
        SweepStale();
    }

    /// <summary>Every folder of this run (the end of the run).</summary>
    internal static void DeleteAll()
    {
        // the connections and files of the apps in memory close with them: a second round takes what the first could not
        for (var round = 0; round < 2 && !Made.IsEmpty; round++)
        {
            foreach (var path in Made.Keys)
            {
                if (TryDelete(path))
                {
                    Made.TryRemove(path, out _);
                }
            }
        }
    }

    private static void SweepStale()
    {
        try
        {
            var limit = DateTime.UtcNow - Stale;
            foreach (var dir in new DirectoryInfo(Path.GetTempPath()).EnumerateDirectories(Prefix + "*"))
            {
                if (dir.LastWriteTimeUtc < limit && dir.CreationTimeUtc < limit)
                {
                    TryDelete(dir.FullName);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the temporary folder could not be listed: nothing to sweep
        }
    }

    private static bool TryDelete(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }

                Directory.Delete(path, recursive: true);
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

/// <summary>
/// xUnit's test framework of this assembly with one addition: when the run is over (after the last test, before VSTest ends the test host – which does not
/// wait for <see cref="AppDomain.ProcessExit"/>), the temporary folders of the run are deleted.
/// </summary>
public sealed class CleaningTestFramework(Xunit.Abstractions.IMessageSink sink) : Xunit.Sdk.XunitTestFramework(sink), IDisposable
{
    // the interface again: xUnit disposes the framework through IDisposable, and the base's Dispose is not virtual
    void IDisposable.Dispose()
    {
        base.Dispose();
        TempFolders.DeleteAll();
    }
}
