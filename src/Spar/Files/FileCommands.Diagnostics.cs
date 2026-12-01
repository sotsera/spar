using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Spar.Runtime;

namespace Spar.Files;

/// <summary>
/// The page's <c>diagnostics.collect()</c> (decision "M3f's decide-first questions", item 10), under the host's contract
/// <c>spar</c>: <c>collectDiagnostics</c> (<c>{"activation"}</c>; refused with <c>notAllowed</c> unless the page sent
/// it during a user's action, as <c>openExternal</c> is). It asks where to save through the app's
/// <see cref="IFileDialogs"/>, suggesting <c>&lt;app id&gt;-diagnostics-&lt;UTC date&gt;.zip</c>, writes the zip
/// there with a safe write, off the window's thread, and answers with the file's grant. The errors are the save
/// dialog's and the write's, and <c>notAllowed</c>.
/// </summary>
internal sealed partial class FileCommands
{
    public const string CollectDiagnostics = "collectDiagnostics";

    private async Task<SparOutcome> CollectDiagnosticsAsync(long callId, FileRequest request, CancellationToken cancellationToken)
    {
        if (request.Boolean("activation") is not true)
        {
            return ShellError(new ShellError.NotAllowed("diagnostics are collected only during a user's action, such as a click"));
        }

        var health = dispatcher.Services.GetRequiredService<Health.AppHealth>();
        await using var scope = dispatcher.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<SparCall>().Start(callId, Bridge.HostCommands.Contract, CollectDiagnostics, SparCaller.Page, cancellationToken, window);
        var dialogs = scope.ServiceProvider.GetRequiredService<IFileDialogs>();
        var options = new SaveFileOptions
        {
            Title = request.String("title"),
            Filters = [new FileFilter("Zip archive", "*.zip")],
            SuggestedName = SuggestedName(health.AppId, DateTimeOffset.UtcNow),
        };

        var saved = await dialogs.SaveAsync(options, cancellationToken);
        if (!saved.TryGetValue(out var target))
        {
            return DialogError(saved.Error);
        }

        var written = await Task.Run(() => target.WriteAsync(health.WriteZipAsync, cancellationToken), cancellationToken);
        return written.IsSuccess ? Value(writer => SparGrants.Write(writer, target)) : AccessError(written.Error);
    }

    /// <summary>The name the save dialog suggests: <c>com.example.notebook-diagnostics-2026-11-30.zip</c>.</summary>
    internal static string SuggestedName(string appId, DateTimeOffset now)
    {
        var id = appId.Length > 0 ? appId : "app";
        return $"{id}-diagnostics-{now.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.zip";
    }
}
