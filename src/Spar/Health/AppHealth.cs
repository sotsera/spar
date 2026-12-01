using System.Reflection;
using System.Runtime.InteropServices;
using Spar.Files;

namespace Spar.Health;

/// <summary>
/// The app's <see cref="IAppHealth"/> (decisions "M3f's decide-first questions", items 9 and 10, and "M3f: the
/// system-services spike's proposals", items 1, 2 and 7). A desktop host makes one per process: the instance that holds
/// the single-instance lock calls <see cref="Begin"/>, which turns the previous run's mark into a record when that run
/// ended without a clean exit and without one, then leaves this run's mark, and <see cref="End"/> at a clean exit. The
/// crash handler writes a record through <see cref="Record"/>. The test host calls <see cref="Load"/> only.
/// </summary>
internal sealed class AppHealth : IAppHealth
{
    private readonly SparFolders _folders;
    private readonly CrashRecords _records;
    private volatile string? _engineVersion;
    private string _runId = "";
    private DateTimeOffset _started;

    public AppHealth(SparFolders folders, string appId, Assembly? appAssembly)
    {
        _folders = folders;
        _records = new CrashRecords(folders.Crashes);
        AppId = appId;
        AppVersion = VersionOf(appAssembly);
        SparVersion = VersionOf(typeof(AppHealth).Assembly);
        Os = RuntimeInformation.OSDescription + " " + RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant();
    }

    public string AppId { get; }

    public string AppVersion { get; }

    public string SparVersion { get; }

    public string Os { get; }

    /// <summary>The web engine's version, once the host knows it (WebView2's Runtime, WebKitGTK).</summary>
    public string? EngineVersion
    {
        get => _engineVersion;
        set => _engineVersion = value;
    }

    public CrashRecord? LastCrash { get; private set; }

    internal CrashRecords Records => _records;

    internal SparFolders Folders => _folders;

    /// <summary>
    /// At the start of the instance that holds the single-instance lock: the previous run's crash, its unexpected end
    /// recorded if it left a mark that never ended, the oldest records pruned, and this run's mark.
    /// </summary>
    public void Begin(string runId)
    {
        _runId = runId;
        _started = DateTimeOffset.UtcNow;
        var previous = _records.ReadMark();
        var records = _records.Read();
        if (previous is { Ended: false } && !records.Any(record => record.RunId == previous.RunId))
        {
            var unexpected = UnexpectedEnd(previous);
            _ = _records.Write(unexpected, previous.RunId);
            records = _records.Read();
        }

        LastCrash = Newest(records, previous);
        _records.Prune();
        _records.WriteMark(new RunMark(runId, _started, Ended: false, AppVersion, SparVersion, Os));
    }

    /// <summary>A clean exit: the mark says the run ended, so the next start records nothing for it.</summary>
    public void End()
    {
        if (_runId.Length == 0)
        {
            return;
        }

        _records.WriteMark(new RunMark(_runId, _started, Ended: true, AppVersion, SparVersion, Os));
    }

    /// <summary>A test run: the newest record in its own crashes folder, with no mark read or written.</summary>
    public void Load() => LastCrash = Newest(_records.Read(), previous: null);

    /// <summary>
    /// Writes the record of an unhandled exception, synchronously, as the process ends. Returns the file's path, or
    /// null when it could not be written.
    /// </summary>
    public string? Record(object exceptionObject, string runId)
    {
        var record = FromException(exceptionObject, DateTimeOffset.UtcNow, System.Threading.Thread.CurrentThread);
        return _records.Write(record, runId.Length > 0 ? runId : _runId);
    }

    public Task<Result<FileGrant, FileAccessError>> CollectAsync(FolderGrant destination, string fileName, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        return Task.Run(() => CollectIntoAsync(destination, fileName, cancellationToken), cancellationToken);
    }

    /// <summary>The services' default when no host made one (the test host): <see cref="Load"/>ed, with no mark.</summary>
    internal static AppHealth Loaded(SparFolders folders, Runtime.SparCatalog catalog)
    {
        var health = new AppHealth(folders, catalog.AppId ?? "", catalog.AppAssembly);
        health.Load();
        return health;
    }

    /// <summary>Writes the diagnostics zip to <paramref name="output"/>.</summary>
    internal Task WriteZipAsync(Stream output, CancellationToken cancellationToken) =>
        new DiagnosticsZip(this).WriteAsync(output, cancellationToken);

    /// <summary>The record of an exception, its whole text with inner exceptions and stacks in <c>Details</c>.</summary>
    internal CrashRecord FromException(object exceptionObject, DateTimeOffset at, Thread thread)
    {
        var summary = exceptionObject is Exception exception
            ? $"{exception.GetType().FullName}: {exception.Message}"
            : $"A non-exception object was thrown: {exceptionObject}";
        var threadName = string.IsNullOrEmpty(thread.Name) ? $"thread {thread.ManagedThreadId}" : $"{thread.Name} ({thread.ManagedThreadId})";
        return new CrashRecord(at, summary, AppVersion, Os)
        {
            Details = exceptionObject.ToString(),
            Thread = threadName,
            SparVersion = SparVersion,
            EngineVersion = EngineVersion,
        };
    }

    private async Task<Result<FileGrant, FileAccessError>> CollectIntoAsync(FolderGrant destination, string fileName, CancellationToken cancellationToken)
    {
        var written = await destination.WriteAsync(fileName, WriteZipAsync, cancellationToken);
        if (!written.IsSuccess)
        {
            return written.Error;
        }

        var path = destination.ResolvePath(fileName);
        if (!path.TryGetValue(out var full))
        {
            return path.Error;
        }

        return destination.GrantFile(full) is { } grant ? grant : new FileAccessError.GrantExpired();
    }

    /// <summary>
    /// The record of a run whose mark never ended: its time is the last time the run was known to be alive, its log's
    /// last write when that is after its start.
    /// </summary>
    private CrashRecord UnexpectedEnd(RunMark previous)
    {
        var at = previous.Started;
        var log = new FileInfo(Path.Combine(_folders.Logs, Logging.LogFile.FileName));
        if (log.Exists && log.LastWriteTimeUtc > at.UtcDateTime)
        {
            at = new DateTimeOffset(log.LastWriteTimeUtc, TimeSpan.Zero);
        }

        return new CrashRecord(at, CrashRecords.UnexpectedEnd, previous.AppVersion, previous.Os)
        {
            EndedUnexpectedly = true,
            SparVersion = previous.SparVersion,
        };
    }

    /// <summary>
    /// The newest record of the previous run, or one another process of the app wrote since it started (a relaunch);
    /// any record when there is no mark.
    /// </summary>
    private static CrashRecord? Newest(IReadOnlyList<(CrashRecord Record, string RunId)> records, RunMark? previous)
    {
        foreach (var (record, runId) in records)
        {
            if (previous is null || runId == previous.RunId || record.At > previous.Started)
            {
                return record;
            }
        }

        return null;
    }

    private static string VersionOf(Assembly? assembly)
    {
        if (assembly is null)
        {
            return "";
        }

        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return informational ?? assembly.GetName().Version?.ToString() ?? "";
    }
}
