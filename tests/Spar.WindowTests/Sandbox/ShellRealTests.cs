using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Spar.Windows;
using static Spar.WindowTests.FocusAndDialogTests;

namespace Spar.WindowTests;

/// <summary>
/// The Windows shell for real, in the guest's user session (<c>docs/app-model.md</c> 6.6): a link opens in the default
/// browser; an <c>.html</c> file opens in its default program (Edge, the one program every guest has); a type no program
/// is registered for answers <c>NoHandler</c> with no "How do you want to open this file?" shown, and so does
/// <c>.txt</c>, whose association names a Notepad the guest does not have; a file is shown selected in an Explorer
/// window of its folder, and a folder opens in one. Only in Windows Sandbox, since these start programs on the desktop;
/// the test closes them after, so the tests after it find the desktop as it was.
/// </summary>
[Trait(SandboxLane.Trait, "UserSession")]
[Collection(nameof(UserSessionCollection))]
[SupportedOSPlatform("windows10.0.17763")]
public sealed partial class ShellRealTests
{
    private const uint WmClose = 0x0010;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Explicit = true)]
    public async Task Links_files_and_folders_open_with_the_systems_own_programs()
    {
        SandboxLane.SkipUnlessUserSession();
        var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "spar-shell-" + Environment.ProcessId)).FullName;
        var page = Path.Combine(folder, "notes.html");
        var text = Path.Combine(folder, "notes.txt");
        var unknown = Path.Combine(folder, "data.sparunknown");
        await File.WriteAllTextAsync(page, "<!doctype html><title>Spar shell notes</title><p>Spar</p>", Token);
        await File.WriteAllTextAsync(text, "Spar", Token);
        await File.WriteAllTextAsync(unknown, "?", Token);
        try
        {
            await CheckAsync(new WindowsShell(), folder, page, text, unknown);
        }
        finally
        {
            CloseWhatOpened(folder);
        }
    }

    private static async Task CheckAsync(WindowsShell shell, string folder, string page, string text, string unknown)
    {
        var opened = await shell.OpenFileAsync(page, Token);
        Assert.True(opened.IsSuccess, $"notes.html did not open: {opened}");
        await StepAsync(() => TopLevelTitles().Any(title => title.Contains("Spar shell notes", StringComparison.Ordinal)), "notes.html opens in its default program");

        // The page first: the link then opens as a tab of the same browser window, whose title is its active tab's.
        var link = await shell.OpenUriAsync("https://example.com/", Token);
        Assert.True(link.IsSuccess, $"The link did not open: {link}");
        await StepAsync(
            () => TopLevelTitles().Any(title => title.Contains("example.com", StringComparison.OrdinalIgnoreCase) || title.Contains("Example Domain", StringComparison.Ordinal)),
            "the browser shows the link");

        // A type with no program, and .txt, whose program the guest does not have: no chooser either way.
        var none = await shell.OpenFileAsync(unknown, Token);
        var notes = await shell.OpenFileAsync(text, Token);
        await Task.Delay(1_000, Token);
        SandboxLane.Note($"Shell: data.sparunknown answered {none}, notes.txt {notes}; the chooser is {(Process.GetProcessesByName("OpenWith").Length > 0 ? "open" : "not open")}");
        Assert.IsType<ShellError.NoHandler>(none.Error);
        Assert.IsType<ShellError.NoHandler>(notes.Error);
        Assert.Empty(Process.GetProcessesByName("OpenWith"));

        var shownFile = await shell.RevealAsync(text, isFolder: false, Token);
        Assert.True(shownFile.IsSuccess, $"The file was not shown: {shownFile}");
        var folderName = Path.GetFileName(folder);
        await StepAsync(() => TopLevelTitles().Any(title => title.Contains(folderName, StringComparison.OrdinalIgnoreCase)), "Explorer shows the folder");
        SandboxLane.Note($"Shell: the link, notes.html and the folder opened; windows: {string.Join(" | ", TopLevelTitles())}");

        var shownFolder = await shell.RevealAsync(folder, isFolder: true, Token);
        Assert.True(shownFolder.IsSuccess, $"The folder was not opened: {shownFolder}");
    }

    /// <summary>Closes what the test opened in the guest: the browser, a chooser, and the folder's Explorer windows.</summary>
    private static void CloseWhatOpened(string folder)
    {
        foreach (var process in Process.GetProcessesByName("msedge").Concat(Process.GetProcessesByName("OpenWith")))
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // It ended meanwhile.
            }
        }

        var name = Path.GetFileName(folder);
        foreach (var (window, title) in TopLevelWindows())
        {
            if (title.Contains(name, StringComparison.OrdinalIgnoreCase))
            {
                _ = PostMessageW(window, WmClose, 0, 0);
            }
        }
    }

    /// <summary>A step's wait; when it times out, the windows and processes seen go to the evidence first.</summary>
    private static async Task StepAsync(Func<bool> done, string what)
    {
        try
        {
            await UntilAsync(() => Task.FromResult(done()), what, seconds: 20);
        }
        catch (Xunit.Sdk.TrueException)
        {
            var processes = Process.GetProcesses().Select(process => process.ProcessName).Distinct().Order();
            SandboxLane.Note($"Shell: {what} timed out; windows: {string.Join(" | ", TopLevelTitles())}; processes: {string.Join(", ", processes)}");
            throw;
        }
    }

    private static List<string> TopLevelTitles() => [.. TopLevelWindows().Select(window => window.Title)];

    /// <summary>The desktop's visible top-level windows that have a title.</summary>
    private static unsafe List<(nint Handle, string Title)> TopLevelWindows()
    {
        var windows = new List<(nint Handle, string Title)>();
        var handle = GCHandle.Alloc(windows);
        try
        {
            _ = EnumWindows(&Collect, GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }

        return windows;
    }

    [UnmanagedCallersOnly]
    private static unsafe int Collect(nint window, nint data)
    {
        if (!IsWindowVisible(window))
        {
            return 1;
        }

        var buffer = stackalloc char[256];
        var length = GetWindowTextW(window, buffer, 256);
        if (length > 0 && GCHandle.FromIntPtr(data).Target is List<(nint Handle, string Title)> windows)
        {
            windows.Add((window, new string(buffer, 0, length)));
        }

        return 1;
    }

    [LibraryImport("user32.dll")]
    private static unsafe partial int EnumWindows(delegate* unmanaged<nint, nint, int> callback, nint data);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(nint window);

    [LibraryImport("user32.dll")]
    private static unsafe partial int GetWindowTextW(nint window, char* text, int length);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessageW(nint window, uint message, nint wParam, nint lParam);
}
