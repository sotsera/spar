namespace Spar;

/// <summary>
/// A crash of an earlier run (<c>docs/app-model.md</c> 3.13): an unhandled .NET exception, recorded as the process
/// ended, or a run that ended without a clean exit and without such a record (a native fault, a stack overflow,
/// <c>Environment.FailFast</c>, a killed process), found by the next start.
/// </summary>
/// <param name="At">When it happened: the exception's time, or for an unexpected end the last time the run was known to be alive.</param>
/// <param name="Exception">The exception's type and message, or a sentence saying the run ended unexpectedly.</param>
/// <param name="AppVersion">The app's version in that run.</param>
/// <param name="OsVersion">The OS that run was on.</param>
public sealed record CrashRecord(DateTimeOffset At, string Exception, string AppVersion, string OsVersion)
{
    /// <summary>Whether the run ended with no exception recorded, and the next start found it.</summary>
    public bool EndedUnexpectedly { get; init; }

    /// <summary>The exception's full text, inner exceptions and stacks included; null for an unexpected end.</summary>
    public string? Details { get; init; }

    /// <summary>The thread the exception reached the top of, by name or id; null for an unexpected end.</summary>
    public string? Thread { get; init; }

    /// <summary>Spar's version in that run.</summary>
    public string SparVersion { get; init; } = "";

    /// <summary>The web engine's version in that run, when it had started: WebView2's Runtime or WebKitGTK.</summary>
    public string? EngineVersion { get; init; }
}

/// <summary>
/// The app's health across runs (<c>docs/app-model.md</c> 3.13), injectable. Spar never uploads anything by itself:
/// what happens with a crash or a collected zip is the app's choice.
/// </summary>
public interface IAppHealth
{
    /// <summary>
    /// The newest crash recorded since the previous start, or null: the previous run's unhandled exception, or its end
    /// without a clean exit. A later start no longer reports it.
    /// </summary>
    CrashRecord? LastCrash { get; }

    /// <summary>
    /// Packs the log files, the crash records, <c>logging.json</c> and an <c>about.json</c> (versions, the OS, the engine,
    /// the folders' sizes) into one zip named <paramref name="fileName"/> in <paramref name="destination"/>, written
    /// safely, off the caller's thread. Never the app's settings, saved window places, credentials or the browser
    /// profile. The folder grant must allow writing.
    /// </summary>
    Task<Result<FileGrant, FileAccessError>> CollectAsync(FolderGrant destination, string fileName, CancellationToken cancellationToken);
}
