using Spar.Hosting;
using Spar.Windows.Interop;

namespace Spar.Windows;

/// <summary>How a failed start maps to the start-up dialog's problem (plan section 3, "Missing prerequisites").</summary>
internal sealed partial class BrowserView
{
    /// <summary>
    /// A start that failed after the checks of <see cref="Prerequisites"/> passed (plan section 3, "Missing
    /// prerequisites", step 5): environment creation succeeds even without a browser, so a broken Runtime shows here,
    /// mostly at controller creation. A Runtime that vanished since the check reads as missing; an interface the
    /// Runtime lacks, as too old.
    /// </summary>
    internal static StartupProblem StartupProblemOf(Exception exception, string? runtimeVersion) => exception switch
    {
        DllNotFoundException => new StartupProblem(
            StartupProblemKind.Missing, "WebView2 loader", null, null, "The app's file WebView2Loader.dll is missing. Install the app again.", null),
        WebView2Exception { Code: unchecked((int)0x80070002) } when runtimeVersion is null => Prerequisites.DecideRuntime(
            unchecked((int)0x80070002), null, Prerequisites.MinimumRuntime, comparisonFailed: false, comparison: 0)!,
        WebView2Exception { Code: unchecked((int)0x8007139F) or unchecked((int)0x8000FFFF) } and var different => new StartupProblem(
            StartupProblemKind.Broken,
            Prerequisites.Runtime,
            runtimeVersion,
            Prerequisites.MinimumRuntime,
            $"Another program uses this app's browser data folder with different settings (error 0x{different.Code:X8}). Close it, then start the app again.",
            null),
        InvalidCastException => new StartupProblem(
            StartupProblemKind.TooOld,
            Prerequisites.Runtime,
            runtimeVersion,
            Prerequisites.MinimumRuntime,
            "The Microsoft Edge WebView2 Runtime on this computer lacks a feature this app needs. Update it from Microsoft, then start the app again.",
            Prerequisites.RuntimeDownload),
        WebView2Exception failed => Prerequisites.ControllerFailed(runtimeVersion, failed.Code),
        _ => Prerequisites.ControllerFailed(runtimeVersion, exception.HResult),
    };
}
