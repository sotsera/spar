using System.IO.Enumeration;
using System.Runtime.CompilerServices;
using Spar.Hosting;

namespace Spar.Machine;

/// <summary>
/// The app's <see cref="IResourceUsage"/> (decision "Resource usage API"; <c>docs/evidence/resource-usage</c>): memory
/// from <see cref="IMemorySource"/>, read on the thread pool; a watch that samples only while enumerated and yields
/// only real changes; and a walk of the data folders on request.
/// </summary>
internal sealed class SparResourceUsage(IMemorySource memory, SparFolders folders, BrowserProfile profile, TimeProvider time) : IResourceUsage
{
    /// <summary>The smallest change a watch yields, besides 1 % of the value: a status bar shows megabytes.</summary>
    internal const long MinimumChange = 1024 * 1024;

    public async Task<MemoryUsage> GetMemoryAsync(CancellationToken cancellationToken)
    {
        // Off the caller's thread, which may be a window's: on Linux a sample reads /proc.
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        cancellationToken.ThrowIfCancellationRequested();

        var sample = new MemorySample();
        memory.Read(sample);
        return Usage(sample);
    }

    public IAsyncEnumerable<MemoryUsage> WatchMemory(TimeSpan interval, CancellationToken cancellationToken)
    {
        // Checked here, at the call, rather than at the first MoveNextAsync of the iterator.
        ArgumentOutOfRangeException.ThrowIfLessThan(interval, IResourceUsage.MinimumInterval);
        return Watch(interval, cancellationToken);
    }

    public async Task<Result<DiskUsage, FileAccessError>> GetDiskAsync(CancellationToken cancellationToken)
    {
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        try
        {
            var profileBytes = profile.InMemory ? 0 : FolderBytes(profile.InUse ?? profile.Requested, cancellationToken);
            var dataBytes = FolderBytes(folders.Data, cancellationToken);
            var cacheBytes = FolderBytes(folders.Cache, cancellationToken);
            return new DiskUsage(profileBytes, dataBytes, cacheBytes);
        }
        catch (UnauthorizedAccessException)
        {
            return new FileAccessError.AccessDenied();
        }
        catch (IOException exception)
        {
            return new FileAccessError.Failed(exception.Message);
        }
    }

    /// <summary>Whether <paramref name="sample"/> differs enough from <paramref name="last"/> to be yielded.</summary>
    internal static bool Changed(MemoryUsage last, MemorySample sample)
    {
        if (Moved(last.AppBytes, sample.AppBytes) || Moved(last.EngineBytes, sample.EngineBytes()))
        {
            return true;
        }

        if (last.Engine.Count != sample.Engine.Count)
        {
            return true;
        }

        for (var index = 0; index < sample.Engine.Count; index++)
        {
            if (!string.Equals(last.Engine[index].Kind, sample.Engine[index].Kind, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The bytes of the files under <paramref name="folder"/>, 0 when it does not exist. A directory walk opens no file,
    /// so files the browser holds locked are counted too. Links are not followed: what they point to is not the app's.
    /// </summary>
    internal static long FolderBytes(string folder, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(folder))
        {
            return 0;
        }

        long total = 0;
        var files = 0;
        using var walk = new SizeWalk(folder);
        while (walk.MoveNext())
        {
            total += walk.Current;
            files++;
            if (files % 256 == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }
        }

        return total;
    }

    private static bool Moved(long last, long now)
    {
        var threshold = Math.Max(MinimumChange, last / 100);
        return Math.Abs(now - last) > threshold;
    }

    private static MemoryUsage Usage(MemorySample sample)
    {
        var engine = new ProcessMemory[sample.Engine.Count];
        for (var index = 0; index < engine.Length; index++)
        {
            engine[index] = new ProcessMemory(sample.Engine[index].Kind, sample.Engine[index].Bytes);
        }

        var engineBytes = sample.EngineBytes();
        return new MemoryUsage(engineBytes + sample.AppBytes, engineBytes, sample.AppBytes, engine);
    }

    private async IAsyncEnumerable<MemoryUsage> Watch(TimeSpan interval, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        cancellationToken.ThrowIfCancellationRequested();

        var sample = new MemorySample();
        MemoryUsage? last = null;
        using var timer = new PeriodicTimer(interval, time);
        while (true)
        {
            memory.Read(sample);
            if (last is null || Changed(last, sample))
            {
                last = Usage(sample);
                yield return last;
            }

            // Ticks missed while the reader was slow are not made up: the next sample is the newest anyway.
            if (!await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                yield break;
            }
        }
    }

    /// <summary>
    /// Each file's length, hidden and system files included (the default options skip them), without following links,
    /// and with a file or folder that disappears during the walk (a cache evicting entries) skipped.
    /// </summary>
    private sealed class SizeWalk(string folder) : FileSystemEnumerator<long>(folder, new EnumerationOptions
    {
        RecurseSubdirectories = true,
        AttributesToSkip = 0,
        IgnoreInaccessible = false,
    })
    {
        // ERROR_FILE_NOT_FOUND and ERROR_PATH_NOT_FOUND on Windows; ENOENT on Linux.
        private const int NotFound = 2;
        private const int PathNotFound = 3;

        protected override bool ShouldIncludeEntry(ref FileSystemEntry entry) => !entry.IsDirectory;

        protected override bool ShouldRecurseIntoEntry(ref FileSystemEntry entry) =>
            (entry.Attributes & FileAttributes.ReparsePoint) == 0;

        protected override long TransformEntry(ref FileSystemEntry entry) => entry.Length;

        protected override bool ContinueOnError(int error) =>
            error == NotFound || (OperatingSystem.IsWindows() && error == PathNotFound);
    }
}
