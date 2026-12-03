using Spar.External;
using Spar.Files;

namespace Spar.Tests.Files;

/// <summary>
/// Opening things outside the app (<c>docs/app-model.md</c> 6.6): the app's rules before the host's shell. A link
/// follows the navigation lock's rules; a file opens only when its type was declared, and not when the OS reports it
/// as able to run code unless declared dangerous; an expired grant opens nothing; a host without a shell fails with
/// its reason. The OS's own judgement is a fake here, and real in the window tests.
/// </summary>
public sealed class ShellTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("spar-shell-").FullName;
    private readonly FakeShell _native = new();

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task A_declared_type_opens_and_an_undeclared_one_is_refused_with_how_to_declare_it()
    {
        var shell = Shell(options => options.AllowOpening(".csv", ".PDF"));

        var csv = await shell.OpenAsync(Grant("report.csv"), CancellationToken.None);
        var pdf = await shell.OpenAsync(Grant("Manual.Pdf"), CancellationToken.None);
        var txt = await shell.OpenAsync(Grant("notes.txt"), CancellationToken.None);
        var none = await shell.OpenAsync(Grant("README"), CancellationToken.None);

        Assert.True(csv.IsSuccess && pdf.IsSuccess);
        Assert.Contains("'.txt' files are not among the types this app opens", Refusal(txt), StringComparison.Ordinal);
        Assert.Contains("files without an extension", Refusal(none), StringComparison.Ordinal);
        Assert.Equal(["file report.csv", "file Manual.Pdf"], _native.Opened.Select(Name));
    }

    [Fact]
    public async Task A_type_the_os_calls_dangerous_stays_refused_unless_declared_dangerous()
    {
        var danger = new FakeDanger(".bat", ".reg");
        var declared = Shell(options => options.AllowOpening(".bat"), danger);
        var dangerous = Shell(options => options.AllowDangerous(".reg"), danger);

        var bat = await declared.OpenAsync(Grant("run.bat"), CancellationToken.None);
        var reg = await dangerous.OpenAsync(Grant("settings.reg"), CancellationToken.None);

        Assert.Contains("can run code", Refusal(bat), StringComparison.Ordinal);
        Assert.True(reg.IsSuccess);
        Assert.Equal(["file settings.reg"], _native.Opened.Select(Name));
    }

    [Fact]
    public async Task Without_the_os_judgement_every_file_counts_as_dangerous()
    {
        var shell = new SparShell(Options(options => options.AllowOpening(".csv")), _native, danger: null);

        var refused = await shell.OpenAsync(Grant("report.csv"), CancellationToken.None);

        Assert.Contains("can run code", Refusal(refused), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("https://learn.microsoft.com/sql/", null)]
    [InlineData("mailto:team@example.com", null)]
    [InlineData("tel:+390000000", null)]
    [InlineData("file:///C:/Windows/notepad.exe", "only http, https, mailto and tel")]
    [InlineData("https://user:secret@example.com/", "credentials")]
    [InlineData("javascript:alert(1)", "only http, https, mailto and tel")]
    public async Task A_link_follows_the_navigation_locks_rules(string address, string? refusal)
    {
        var shell = Shell(_ => { });

        var opened = await shell.OpenExternalAsync(new Uri(address), CancellationToken.None);

        if (refusal is null)
        {
            Assert.True(opened.IsSuccess);
            Assert.Equal($"link {address}", Name(_native.Opened.Single()));
        }
        else
        {
            Assert.Contains(refusal, Refusal(opened), StringComparison.Ordinal);
            Assert.Empty(_native.Opened);
        }
    }

    [Fact]
    public async Task The_apps_own_pages_never_open_outside_it()
    {
        var shell = Shell(_ => { });

        var own = await shell.OpenExternalAsync(new Uri(_native.Origin + "/other.html"), CancellationToken.None);

        Assert.Contains("the app's own pages", Refusal(own), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Files_and_folders_are_revealed_and_an_expired_grant_opens_nothing()
    {
        var time = new ManualTime();
        var table = new GrantTable(time);
        var shell = Shell(options => options.AllowOpening(".csv"));
        var file = table.AddFile(File(Path.Combine(_folder, "report.csv")), canWrite: false, TimeSpan.FromMinutes(1))!;
        var folder = table.AddFolder(_folder, FolderAccess.Read, null)!;

        var shownFile = await shell.RevealAsync(file, CancellationToken.None);
        var shownFolder = await shell.RevealAsync(folder, CancellationToken.None);
        time.Advance(TimeSpan.FromMinutes(2));
        var expired = await shell.OpenAsync(file, CancellationToken.None);

        Assert.True(shownFile.IsSuccess && shownFolder.IsSuccess);
        Assert.Equal(["reveal report.csv", $"reveal folder {Path.GetFileName(_folder)}"], _native.Opened.Select(Name));
        Assert.Contains("expired", Refusal(expired), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_host_without_a_shell_fails_with_its_reason()
    {
        var shell = new SparShell(Options(options => options.AllowOpening(".csv")));

        var link = await shell.OpenExternalAsync(new Uri("https://example.com/"), CancellationToken.None);
        var file = await shell.OpenAsync(Grant("report.csv"), CancellationToken.None);

        Assert.Contains("opens nothing outside the app", Assert.IsType<ShellError.Failed>(link.Error).Reason, StringComparison.Ordinal);
        Assert.IsType<ShellError.Failed>(file.Error);
    }

    [Theory]
    [InlineData("csv")]
    [InlineData(".")]
    [InlineData(".tar.gz")]
    [InlineData("./x")]
    [InlineData(".c sv")]
    public void An_extension_that_is_not_one_is_refused_when_declared(string extension)
    {
        var options = Options(_ => { });

        var refused = Assert.Throws<ArgumentException>(() => options.AllowOpening(extension));

        Assert.Contains("a dot, then letters", refused.Message, StringComparison.Ordinal);
    }

    private static string Refusal(Result<ShellError> outcome) => Assert.IsType<ShellError.NotAllowed>(outcome.Error).Reason;

    private static string Name(SparShellCall call) => call.IsFolder ? $"{call.Kind} folder {Path.GetFileName(call.Target)}" : $"{call.Kind} {(call.Kind == "link" ? call.Target : Path.GetFileName(call.Target))}";

    private static ShellOptions Options(Action<ShellOptions> configure)
    {
        var options = new ShellOptions();
        configure(options);
        return options;
    }

    private SparShell Shell(Action<ShellOptions> configure, IFileDanger? danger = null) =>
        new(Options(configure), _native, danger ?? new FakeDanger());

    private FileGrant Grant(string name) =>
        new GrantTable(TimeProvider.System).AddFile(File(Path.Combine(_folder, name)), canWrite: false, null)!;

    private static string File(string path)
    {
        System.IO.File.WriteAllText(path, "x");
        return path;
    }

    private sealed record SparShellCall(string Kind, string Target, bool IsFolder);

    private sealed class FakeShell : INativeShell
    {
        public List<SparShellCall> Opened { get; } = [];

        public string Origin => "https://app.localhost";

        public Task<Result<ShellError>> OpenUriAsync(string uri, CancellationToken cancellationToken) => Record("link", uri, false);

        public Task<Result<ShellError>> OpenFileAsync(string path, CancellationToken cancellationToken) => Record("file", path, false);

        public Task<Result<ShellError>> RevealAsync(string path, bool isFolder, CancellationToken cancellationToken) => Record("reveal", path, isFolder);

        private Task<Result<ShellError>> Record(string kind, string target, bool isFolder)
        {
            Opened.Add(new SparShellCall(kind, target, isFolder));
            return Task.FromResult<Result<ShellError>>(Result.Success);
        }
    }

    private sealed class FakeDanger(params string[] dangerous) : IFileDanger
    {
        public bool IsDangerous(string path) => dangerous.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);
    }

    private sealed class ManualTime : TimeProvider
    {
        private DateTimeOffset _now = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
