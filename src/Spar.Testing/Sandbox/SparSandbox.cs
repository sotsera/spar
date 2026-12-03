using System.Reflection;
using System.Runtime.Versioning;

namespace Spar.Testing;

/// <summary>
/// Tests that run inside Windows Sandbox (<c>docs/guide/sandbox-tests.md</c>; decision "Sandbox tests for app authors
/// take xUnit's own Trait"): an end-to-end test tagged <c>[Trait(SparSandbox.Lane, SparSandbox.UserSession)]</c> (windows,
/// real input and focus, in the guest's signed-in user) or <c>[Trait(SparSandbox.Lane, SparSandbox.System)]</c> (as
/// SYSTEM, no window) is skipped in an ordinary run, and runs in one sandbox when the end-to-end project is tested with
/// <c>SPAR_SANDBOX=run</c>: the build publishes the project with NativeAOT, the run starts the sandbox, runs the tagged
/// tests there, and reports each one as a test of the run. The user-session lane opens the Sandbox client window, which
/// takes this desktop's foreground a few times, so it also needs <c>SPAR_SANDBOX_DESKTOP=allow</c>.
/// </summary>
public static class SparSandbox
{
    /// <summary>The trait's name: <c>[Trait(SparSandbox.Lane, SparSandbox.UserSession)]</c>.</summary>
    public const string Lane = "Sandbox";

    /// <summary>The lane run as SYSTEM, with no user signed in: no window can open there.</summary>
    public const string System = "System";

    /// <summary>The lane run in the guest's signed-in user session: windows, real input and focus.</summary>
    public const string UserSession = "UserSession";

    /// <summary>The variable that runs the tagged tests in Windows Sandbox, set to <c>run</c> for <c>dotnet test</c> of the end-to-end project.</summary>
    public const string RunVariable = "SPAR_SANDBOX";

    /// <summary>The variable that lets the user-session lane run, set to <c>allow</c> by the person at this computer.</summary>
    public const string DesktopVariable = SandboxDesktopGate.Variable;

    /// <summary>Whether this process is a test run inside a sandbox the runner started, in either lane.</summary>
    public static bool IsGuest => SandboxGuest.IsRunnerGuest;

    /// <summary>Whether this process runs in the signed-in user session of a sandbox the runner started.</summary>
    public static bool IsUserSession => SandboxGuest.IsUserSession;

    /// <summary>
    /// Saves the evidence of a check: a UI Automation dump of the app's windows (<c>name.uia.txt</c>) and a screenshot of
    /// the guest's screen (<c>name.png</c>), under the test results' <c>sandbox</c> folder, which the run brings back to
    /// <c>artifacts/test-results/</c>. Returns the dump. Only in the user-session lane.
    /// </summary>
    [SupportedOSPlatform("windows10.0.17763")]
    public static Task<string> SaveEvidenceAsync(SparBlackBoxApp app, string name)
    {
        ArgumentNullException.ThrowIfNull(app);
        SandboxGuest.EnsureUserSession("capture the screen");
        return SandboxEvidence.SaveAsync(app, ProjectName(), name);
    }

    /// <summary>Adds a timed line to the test results' <c>sandbox/checks.txt</c>: what a check measured, for the record.</summary>
    public static void Note(string line) => SandboxEvidence.Note(ProjectName(), line);

    /// <summary>
    /// Why a test with this <c>Sandbox</c> trait does not run in this process, or null when it does: the user-session lane
    /// runs only in a guest's user session, every other lane in a guest. Spar.Sdk's per-test hook skips with it.
    /// </summary>
    internal static string? SkipReason(IReadOnlyCollection<string> lanes)
    {
        if (lanes.Count == 0)
        {
            return null;
        }

        var needsUser = lanes.Contains(UserSession, StringComparer.OrdinalIgnoreCase);
        if (needsUser ? IsUserSession : IsGuest)
        {
            return null;
        }

        return $"It runs only inside Windows Sandbox: {RunVariable}=run dotnet test --project {ProjectName()} runs it there"
            + (needsUser ? $", with {DesktopVariable}=allow for its user-session lane." : ".");
    }

    private static string ProjectName() => Assembly.GetEntryAssembly()?.GetName().Name ?? "tests";
}
