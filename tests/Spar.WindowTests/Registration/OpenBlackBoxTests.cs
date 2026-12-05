using Spar.Testing;

namespace Spar.WindowTests;

/// <summary>
/// Links and files reaching the app (<c>docs/app-model.md</c> 3.24) on WindowHost's Production executable, started
/// with the arguments its packages register (<c>--spar-link</c> and <c>--spar-file</c> on Windows, <c>--spar-open</c>
/// on Linux): a link that starts the app reaches <c>spar.OnOpen</c> once the page is ready; later launches with a file
/// and with a link are handed to the running app and reach it there, the second process exiting 0; a link with a
/// scheme the app does not declare is dropped with a warning. The system starting the app from a registered scheme or
/// file type is checked in Windows Sandbox and the Linux containers (M4b's exit).
/// </summary>
[Trait("Surface", "BlackBox")]
public sealed class OpenBlackBoxTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_link_starts_the_app_and_later_launches_hand_their_links_and_files_to_it()
    {
        WindowSupport.SkipUnlessBlackBox();
        await using var first = await SparBlackBox.LaunchAsync(Projects.WindowHost, o => AddLink(o, "windowhost:page/1?x=y"), Token);
        await BlackBoxLog.UntilLoggedAsync(first, "window host open: windowhost:page/1?x=y first=True", Token);

        var file = Path.Combine(first.DataRoot, "inbox ünï", "note one.winhost");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "");
        await HandOverAsync(first, OperatingSystem.IsWindows() ? ["--spar-file", file] : ["--spar-open", new Uri(file).AbsoluteUri]);
        await BlackBoxLog.UntilLoggedAsync(first, "window host open: note one.winhost first=False", Token);

        await HandOverAsync(first, OperatingSystem.IsWindows() ? ["--spar-link", "https://example.com/"] : ["--spar-open", "https://example.com/"]);
        await BlackBoxLog.UntilLoggedAsync(first, "1 links or files that opened the app were dropped", Token);
        await HandOverAsync(first, OperatingSystem.IsWindows() ? ["--spar-link", "windowhost:page/2"] : ["--spar-open", "windowhost:page/2"]);
        await BlackBoxLog.UntilLoggedAsync(first, "window host open: windowhost:page/2 first=False", Token);

        Assert.DoesNotContain("https://example.com", await BlackBoxLog.ReadAsync(first, Token), StringComparison.Ordinal);
        Assert.Equal(0, await first.CloseAsync(Token));
    }

    private static void AddLink(SparBlackBoxOptions options, string link)
    {
        options.Arguments.Add(OperatingSystem.IsWindows() ? "--spar-link" : "--spar-open");
        options.Arguments.Add(link);
    }

    /// <summary>A second launch on the first one's data root, which hands its arguments over and exits 0.</summary>
    private static async Task HandOverAsync(SparBlackBoxApp first, string[] arguments)
    {
        await using var second = await SparBlackBox.LaunchAsync(Projects.WindowHost, o =>
        {
            o.DataRoot = first.DataRoot;
            o.WaitForReady = false;
            foreach (var argument in arguments)
            {
                o.Arguments.Add(argument);
            }
        }, Token);
        Assert.Equal(0, await second.WaitForExitAsync(Token));
    }
}
