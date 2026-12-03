using Spar.Hosting;

namespace Spar.Health;

/// <summary>
/// The process's last word on an unhandled .NET exception (decision "M3f: the system-services spike's proposals", item
/// 1): <see cref="AppDomain.UnhandledException"/> writes the crash record, then the log line, and the log is flushed
/// within <see cref="FlushLimitMilliseconds"/>; the process then ends as .NET ends it. It saw every managed failure that ends the
/// process, native callbacks on the UI thread included. Spar does not keep a process alive after one: a process that
/// goes on after an unknown failure is in an unknown state. A faulted task nobody awaited ends nothing and is logged.
/// Only a desktop host installs it: it belongs to the process, which a test process shares between many apps.
/// </summary>
internal static class CrashHandler
{
    /// <summary>How long the crash waits for its log line and the lines before it to reach the disk.</summary>
    public const int FlushLimitMilliseconds = 1_000;

    /// <summary>Installs both handlers for the rest of the process.</summary>
    public static void Install(AppHealth health, HostLog log)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, args) => OnUnhandled(health, log, args.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, args) =>
            log.Warn($"A faulted task nobody awaited: {args.Exception.InnerException?.GetType().FullName ?? args.Exception.GetType().FullName}: {args.Exception.InnerException?.Message ?? args.Exception.Message}");
    }

    /// <summary>Writes the record and the log line; never throws, since nothing above it would catch it.</summary>
    internal static void OnUnhandled(AppHealth health, HostLog log, object exceptionObject)
    {
        string? path = null;
        try
        {
            path = health.Record(exceptionObject, log.RunId);
        }
        catch (Exception)
        {
            // The record is best effort: the log line below still says what happened.
        }

        try
        {
            var where = path is null ? "no crash record could be written" : $"crash record {path}";
            log.Error($"Unhandled exception; the app ends ({where}).", exceptionObject as Exception);
            log.Close(TimeSpan.FromMilliseconds(FlushLimitMilliseconds));
        }
        catch (Exception)
        {
            // Nothing is left to tell.
        }
    }
}
