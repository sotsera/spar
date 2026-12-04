using System.Runtime.Versioning;
using Spar.Testing;

namespace Notebook.EndToEndTests;

/// <summary>
/// The other half of <see cref="InstalledNotebook.KilledRunnerEndsTheAppAsync"/>: run alone in a test process of its
/// own, it launches the Notebook through the black-box fixture, writes the ids of the job's processes to the file
/// <see cref="FileVariable"/> names, and waits until that process is killed. Without the variable it is a skip.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class InstalledAppHolder
{
    public const string FileVariable = "NOTEBOOK_HOLDER_FILE";

    [Fact(Explicit = true)]
    public async Task Holds_the_app_until_its_test_process_is_killed()
    {
        var file = Environment.GetEnvironmentVariable(FileVariable);
        Assert.SkipWhen(file is null, $"Run only by {nameof(InstalledNotebook.KilledRunnerEndsTheAppAsync)}.");
        var token = TestContext.Current.CancellationToken;
        var app = await SparBlackBox.LaunchAsync(Projects.Notebook, cancellationToken: token);

        // The page is in the tree: the browser's processes have started and are in the job.
        await app.Window.GetByRole(SparRole.Heading, new() { Name = "Start your notebook" }).WaitForAsync();
        await File.WriteAllTextAsync(file + ".tmp", string.Join(' ', app.ProcessIds), token);
        File.Move(file + ".tmp", file);
        await Task.Delay(Timeout.Infinite, token);
    }
}
