namespace Spar;

/// <summary>
/// One process of the web engine and its private memory, in bytes. <see cref="Kind"/> is one of the constants below:
/// the engine's own split differs by OS, so an app shows the kinds it gets rather than expecting a fixed set.
/// </summary>
public sealed record ProcessMemory(string Kind, long Bytes)
{
    /// <summary>The browser's main process (Windows).</summary>
    public const string Browser = "browser";

    /// <summary>A process that renders pages: WebView2's renderer, WebKit's web process.</summary>
    public const string Renderer = "renderer";

    /// <summary>The GPU process, when the engine runs one.</summary>
    public const string Gpu = "gpu";

    /// <summary>WebKit's network process (Linux); WebView2's network service is a <see cref="Utility"/>.</summary>
    public const string Network = "network";

    /// <summary>A WebView2 utility process, such as the network or storage service (Windows).</summary>
    public const string Utility = "utility";

    /// <summary>Any other process of the engine: the sandbox's helpers, WebKit's D-Bus proxy.</summary>
    public const string Other = "other";
}

/// <summary>
/// The app's private memory: resident memory that only the app's own processes hold and that no file backs, the same
/// meaning on both OSes (on Windows what Task Manager shows as "Memory"). <see cref="TotalBytes"/> is
/// <see cref="EngineBytes"/> plus <see cref="AppBytes"/>; <see cref="Engine"/> lists the engine's processes.
/// </summary>
/// <param name="TotalBytes">The app's whole private memory: the headline.</param>
/// <param name="EngineBytes">The web engine's processes, its GPU process included.</param>
/// <param name="AppBytes">
/// The app's own process: the backend on Windows; on Linux also GTK and WebKit's user-interface side, which live in it.
/// </param>
/// <param name="Engine">Each engine process with its kind (<see cref="ProcessMemory.Renderer"/> and the others).</param>
public sealed record MemoryUsage(long TotalBytes, long EngineBytes, long AppBytes, IReadOnlyList<ProcessMemory> Engine);

/// <summary>The size of the app's data folders, in bytes; a folder that does not exist counts 0.</summary>
/// <param name="ProfileBytes">
/// The browser profile: its storage and, on Windows, its HTTP cache. 0 when the browser keeps its data in memory.
/// </param>
/// <param name="AppDataBytes">The app's data folder (<see cref="SparFolders.Data"/>).</param>
/// <param name="CacheBytes">The app's cache folder (<see cref="SparFolders.Cache"/>), with WebKit's HTTP cache on Linux.</param>
public sealed record DiskUsage(long ProfileBytes, long AppDataBytes, long CacheBytes);

/// <summary>
/// How much memory and disk the app uses (<c>docs/app-model.md</c> 3.9); inject it. The page sees it only through a
/// contract the app writes, typically a subscription with <c>LatestOnly = true</c> over <see cref="WatchMemory"/> for a
/// status bar, and a command over <see cref="GetDiskAsync"/> for a settings page. Every read runs on the thread pool,
/// never on a window's thread. Under the test host, memory is the test's (<c>app.ResourceUsage.Set(…)</c>), and disk the
/// test's own folders.
/// </summary>
public interface IResourceUsage
{
    /// <summary>The memory now.</summary>
    Task<MemoryUsage> GetMemoryAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The memory now, then every <paramref name="interval"/> while enumerated, until
    /// <paramref name="cancellationToken"/> is cancelled. A sample is yielded only when the app's or the engine's part
    /// moved by more than 1 % or 1 MiB, whichever is larger, since the last one yielded, or when the engine's processes
    /// changed. The interval is at least <see cref="MinimumInterval"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="interval"/> is shorter than <see cref="MinimumInterval"/>.</exception>
    IAsyncEnumerable<MemoryUsage> WatchMemory(TimeSpan interval, CancellationToken cancellationToken);

    /// <summary>
    /// Walks the data folders, on request: a few milliseconds for a usual profile. Files the browser keeps open may show
    /// the size they had when last closed, on Windows. A folder the OS refuses is <see cref="FileAccessError.AccessDenied"/>;
    /// any other failure of the file system is <see cref="FileAccessError.Failed"/>.
    /// </summary>
    Task<Result<DiskUsage, FileAccessError>> GetDiskAsync(CancellationToken cancellationToken);

    /// <summary>The shortest interval <see cref="WatchMemory"/> takes: a status bar shows no more than a few values a second.</summary>
    static TimeSpan MinimumInterval => TimeSpan.FromMilliseconds(250);
}
