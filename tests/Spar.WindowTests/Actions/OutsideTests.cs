using Spar.Testing;
using static Spar.Testing.SparAssertions;

namespace Spar.WindowTests;

/// <summary>
/// Opening things outside the app in real windows (<c>docs/app-model.md</c> 6.6): WindowHost declares <c>.csv</c> and
/// <c>.bat</c>. A link opens from a trusted click and not from script with no user action; a declared type opens, an
/// undeclared one and one the OS reports as able to run code do not; a file and a folder are shown in their folder.
/// Nothing opens under the test host: <c>app.Shell</c> records what would have, while the OS's own judgement of
/// dangerous files stays real. Both hosts.
/// </summary>
[Trait("Surface", "Window")]
public sealed class OutsideTests
{
    [Fact]
    public async Task A_link_opens_from_a_click_and_not_from_script_without_a_user_action()
    {
        await using var host = await HostPage.OpenAsync();
        var status = host.Page.GetByText("Outside:");

        // First, before any click: a click leaves the page a user's action for a few seconds, as browsers do. Only on
        // Windows, whose page API evaluates script with no user action; WebKit runs the page API's script as one.
        if (OperatingSystem.IsWindows())
        {
            await host.Page.EvaluateAsync("window.sparOpenLink('https://example.com/')");
            await Expect(status).ToHaveTextAsync(new System.Text.RegularExpressions.Regex("^Outside: not allowed: a link opens outside the app only during a user's action"));
        }

        await host.ClickAsync("Open the docs");
        await Expect(status).ToHaveTextAsync("Outside: opened https://learn.microsoft.com/");

        Assert.Equal([new SparTestOpening("link", "https://learn.microsoft.com/")], host.App.Shell.Opened);
        host.AssertClean();
    }

    [Fact]
    public async Task A_declared_type_opens_and_an_undeclared_or_dangerous_one_does_not()
    {
        await using var host = await HostPage.OpenAsync();
        var status = host.Page.GetByText("Outside:");
        var folder = Directory.CreateDirectory(Path.Combine(host.App.Folders.DataRoot, "outside")).FullName;
        var csv = Write(folder, "report.csv");
        var txt = Write(folder, "notes.txt");
        var bat = Write(folder, "run.bat");

        await ChooseAsync(host, csv);
        await host.ClickAsync("Open the chosen file");
        await Expect(status).ToHaveTextAsync("Outside: opened report.csv");
        await ChooseAsync(host, txt);
        await host.ClickAsync("Open the chosen file");
        await Expect(status).ToHaveTextAsync(new System.Text.RegularExpressions.Regex("^Outside: not allowed: '\\.txt' files are not among the types this app opens"));

        // Windows reports .bat as able to run code; on Linux a script is dangerous once it can be run.
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(bat, File.GetUnixFileMode(bat) | UnixFileMode.UserExecute);
        }

        await ChooseAsync(host, bat);
        await host.ClickAsync("Open the chosen file");
        await Expect(status).ToHaveTextAsync("Outside: not allowed: the system reports 'run.bat' as a file that can run code");

        Assert.Equal([new SparTestOpening("file", csv)], host.App.Shell.Opened);
        host.AssertClean();
    }

    [Fact]
    public async Task A_file_and_a_folder_are_shown_and_a_type_without_a_program_says_so()
    {
        await using var host = await HostPage.OpenAsync();
        var status = host.Page.GetByText("Outside:");
        var folder = Directory.CreateDirectory(Path.Combine(host.App.Folders.DataRoot, "exports")).FullName;
        var csv = Write(folder, "report.csv");

        await ChooseAsync(host, csv);
        await host.ClickAsync("Show the chosen file");
        await Expect(status).ToHaveTextAsync("Outside: shown report.csv");
        host.App.FileDialogs.Choose(folder);
        await host.ClickAsync("Choose a folder to show");
        await Expect(status).ToHaveTextAsync("Outside: chosen folder exports");
        await host.ClickAsync("Show the chosen folder");
        await Expect(status).ToHaveTextAsync("Outside: shown folder exports");
        host.App.Shell.NoHandler();
        await host.ClickAsync("Open the chosen file");
        await Expect(status).ToHaveTextAsync("Outside: no program");

        Assert.Equal(
            [new SparTestOpening("reveal", csv), new SparTestOpening("reveal", folder), new SparTestOpening("file", csv)],
            host.App.Shell.Opened);
        host.AssertClean();
    }

    private static async Task ChooseAsync(HostPage host, string path)
    {
        host.App.FileDialogs.Choose(path);
        await host.ClickAsync("Choose a file to open");
        await Expect(host.Page.GetByText("Outside:")).ToHaveTextAsync($"Outside: chosen {Path.GetFileName(path)}");
    }

    private static string Write(string folder, string name)
    {
        var path = Path.Combine(folder, name);
        File.WriteAllText(path, "x");
        return path;
    }
}
