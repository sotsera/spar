using Spar.Testing;

namespace Spar.WindowTests;

/// <summary>The black-box app's log file, read while the app still writes it.</summary>
internal static class BlackBoxLog
{
    /// <summary>Waits, at most 20 s, until the log has <paramref name="text"/>; fails with the log otherwise.</summary>
    public static async Task UntilLoggedAsync(SparBlackBoxApp app, string text, CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!(await ReadAsync(app, cancellationToken)).Contains(text, StringComparison.Ordinal))
        {
            Assert.True(DateTime.UtcNow < deadline, $"The app's log has no \"{text}\" after 20 s:{Environment.NewLine}{await ReadAsync(app, cancellationToken)}");
            await Task.Delay(50, cancellationToken);
        }
    }

    /// <summary>The log so far, or nothing before the app wrote it.</summary>
    public static async Task<string> ReadAsync(SparBlackBoxApp app, CancellationToken cancellationToken)
    {
        if (!File.Exists(app.LogFile))
        {
            return "";
        }

        using var log = new StreamReader(new FileStream(app.LogFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        return await log.ReadToEndAsync(cancellationToken);
    }
}
