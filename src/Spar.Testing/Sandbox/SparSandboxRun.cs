using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace Spar.Testing;

/// <summary>One row of a Windows Sandbox run: a guest test, or a lane's own check; it passes, fails or is skipped.</summary>
/// <param name="Name">The row's name: the lane in brackets, then the guest test's name.</param>
/// <param name="Skip">Why the row was skipped, or null.</param>
/// <param name="Failure">Why it failed, with the guest's message and output, or null when it passed or was skipped.</param>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed record SparSandboxCase(string Name, string? Skip, string? Failure);

/// <summary>
/// The host's side of <c>SPAR_SANDBOX=run</c> (<see cref="SparSandbox"/>): the test project's own NativeAOT publication,
/// which the build made for the run, runs in one Windows Sandbox, a lane at a time, only the tests tagged for that lane;
/// each guest test comes back as a row, which the test class Spar.Sdk adds to the project reports as a test. A lane
/// without tagged tests does not run; the user-session lane runs only with <c>SPAR_SANDBOX_DESKTOP=allow</c>, its tests
/// reported as skipped otherwise. The results, the guest's logs and evidence go under
/// <c>artifacts/test-results/&lt;project&gt;/sandbox-runs/</c>.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class SparSandboxRun
{
    /// <summary>The assembly metadata key the build sets to the folder of the project's NativeAOT publication.</summary>
    public const string PayloadKey = "SparSandboxPayload";

    private static readonly TimeSpan LaneDeadline = TimeSpan.FromMinutes(15);

    private static readonly Lock Gate = new();
    private static Task<IReadOnlyList<SparSandboxCase>>? s_run;

    /// <summary>The run's rows, made the first time they are asked for and shared by the process.</summary>
    public static Task<IReadOnlyList<SparSandboxCase>> CasesAsync(Assembly tests)
    {
        ArgumentNullException.ThrowIfNull(tests);
        lock (Gate)
        {
            return s_run ??= RunAsync(tests, CancellationToken.None);
        }
    }

    private static async Task<IReadOnlyList<SparSandboxCase>> RunAsync(Assembly tests, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            return [new("Windows Sandbox", "Windows Sandbox's runner needs Windows 11 with Windows Sandbox turned on.", null)];
        }

        var (available, reason) = await SandboxRunner.AvailableAsync(cancellationToken);
        if (!available)
        {
            return [new("Windows Sandbox", reason, null)];
        }

        var name = tests.GetName().Name!;
        var folder = tests.GetCustomAttributes<AssemblyMetadataAttribute>().SingleOrDefault(attribute => attribute.Key == PayloadKey)?.Value;
        var executable = name + ".exe";
        if (folder is null || !File.Exists(Path.Combine(folder, executable)))
        {
            return [new("Windows Sandbox", null,
                $"The project's NativeAOT publication for the sandbox is missing ({folder ?? "no folder"}): building it with {SparSandbox.RunVariable}=run publishes it.")];
        }

        var cases = new List<SparSandboxCase>();
        var jobs = new List<SandboxJob>();
        foreach (var lane in new[] { SandboxLane.System, SandboxLane.UserSession })
        {
            var arguments = LaneArguments(lane);
            var listed = await ListTestsAsync(folder, executable, arguments, cancellationToken);
            if (listed.Count == 0)
            {
                continue;
            }

            if (lane == SandboxLane.UserSession && !SandboxDesktopGate.IsAllowed)
            {
                cases.AddRange(listed.Select(test => new SparSandboxCase($"[{lane}] {test}", SandboxDesktopGate.SkipReason, null)));
                continue;
            }

            jobs.Add(new SandboxJob(lane.ToString(), folder, executable, lane, LaneDeadline) { Arguments = arguments });
        }

        if (jobs.Count == 0)
        {
            return cases.Count > 0
                ? cases
                : [new("Windows Sandbox", $"No test of {name} has [Trait(SparSandbox.Lane, SparSandbox.System)] or [Trait(SparSandbox.Lane, SparSandbox.UserSession)].", null)];
        }

        var results = Path.Combine(TestArtifacts.Results(name), "sandbox-runs", DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));
        foreach (var result in await new SandboxRunner(results).RunAsync(jobs, cancellationToken))
        {
            cases.Add(new SparSandboxCase($"[{result.Job.Name}] the lane ran and came back", null, CameBack(result)));
            cases.AddRange(result.Tests.Select(test => Row(result, test)));
        }

        return cases;
    }

    /// <summary>
    /// The guest's arguments for a lane: its tests by their trait, explicit ones included. The user-session lane runs
    /// them one at a time: they share the guest's one desktop, its foreground, mouse and keyboard, and two test classes
    /// run in parallel by xUnit fought over them (the Notebook's page menu and input tests, about half of the runs).
    /// </summary>
    internal static List<string> LaneArguments(SandboxLane lane) => lane == SandboxLane.UserSession
        ? ["-trait", $"{SparSandbox.Lane}={lane}", "-explicit", "on", "-parallel", "none"]
        : ["-trait", $"{SparSandbox.Lane}={lane}", "-explicit", "on"];

    /// <summary>
    /// The display names of the tests a payload's arguments select, listed by its executable on the host: it lists
    /// them and runs nothing.
    /// </summary>
    internal static async Task<IReadOnlyList<string>> ListTestsAsync(string folder, string executable, IEnumerable<string> arguments, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(Path.Combine(folder, executable))
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in new[] { "-list", "tests/json" }.Concat(arguments))
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        var output = await process.StandardOutput.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        var open = output.IndexOf('[', StringComparison.Ordinal);
        if (open < 0)
        {
            return [];
        }

        using var document = JsonDocument.Parse(output[open..]);
        return [.. document.RootElement.EnumerateArray().Select(item => item.GetString()!)];
    }

    private static string? CameBack(SandboxJobResult result) =>
        result.Problem is { } problem ? $"{problem} ({result.OutputFolder})"
        : result.Tests.Count == 0 ? $"The lane reported no tests ({result.OutputFolder})."
        : null;

    private static SparSandboxCase Row(SandboxJobResult result, GuestTestResult test)
    {
        var name = $"[{result.Job.Name}] {test.DisplayName}";
        return test.Outcome switch
        {
            GuestOutcome.Passed => new(name, null, null),
            GuestOutcome.Failed => new(name, null, $"Failed in the guest ({result.OutputFolder}):\n{test.Message}\n{test.Output}"),
            GuestOutcome.Unfinished => new(name, null, $"Did not finish in the guest: {test.Message} ({result.Problem})"),
            _ => new(name, $"Skipped in the guest: {test.Message ?? test.Outcome.ToString()}", null),
        };
    }
}
