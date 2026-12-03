using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Spar.Files;
using Spar.Health;
using Spar.Logging;
using Spar.Tests.Files;

namespace Spar.Tests.Health;

/// <summary>
/// <c>diagnostics.collect()</c>'s zip (decisions "M3f's decide-first questions", item 10, and "M3f: the system-services
/// spike's proposals", item 7): Spar's own writer, read back here by .NET's <c>ZipArchive</c>; the logs, the crash
/// records, <c>logging.json</c> and <c>about.json</c>, and nothing else of the app's folders; written into a folder grant
/// with a safe write; and the page's command, which needs a user's action and asks where to save.
/// </summary>
public sealed class DiagnosticsZipTests : IDisposable
{
    private readonly string _root = Path.Combine(TestFolders.Artifacts(), "test-host", "diagnostics", Guid.NewGuid().ToString("N")[..12]);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task The_writer_makes_a_zip_any_reader_opens_with_names_contents_and_checksums()
    {
        var big = new byte[300_000];
        new Random(7).NextBytes(big.AsSpan(0, 100_000));
        using var buffer = new MemoryStream();
        var zip = new ZipWriter(buffer);

        await zip.AddAsync("logs/app.log", Encoding.UTF8.GetBytes("line one\nline two\n"), new DateTime(2026, 11, 30, 10, 15, 30, DateTimeKind.Utc), Token);
        await zip.AddAsync("crashes/crash-é.json", "{}"u8.ToArray(), DateTime.UtcNow, Token);
        await zip.AddAsync("empty.txt", [], DateTime.UtcNow, Token);
        await zip.AddAsync("big.bin", big, DateTime.UtcNow, Token);
        await zip.FinishAsync(Token);

        buffer.Position = 0;
        using var archive = new ZipArchive(buffer, ZipArchiveMode.Read);
        Assert.Equal(["logs/app.log", "crashes/crash-é.json", "empty.txt", "big.bin"], archive.Entries.Select(entry => entry.FullName));
        Assert.Equal("line one\nline two\n", Read(archive, "logs/app.log"));
        Assert.Equal(big, ReadBytes(archive, "big.bin"));
        Assert.Empty(ReadBytes(archive, "empty.txt"));
        Assert.True(archive.GetEntry("big.bin")!.CompressedLength < big.Length);
        Assert.Equal(Crc(big), archive.GetEntry("big.bin")!.Crc32);
        var modified = archive.GetEntry("logs/app.log")!.LastWriteTime.ToUniversalTime();
        Assert.Equal((10, 15), (modified.Hour, modified.Minute));
    }

    [Fact]
    public async Task The_zip_holds_the_logs_the_records_logging_json_and_about_json_and_nothing_else()
    {
        var folders = SparFolders.ForTest(_root);
        Directory.CreateDirectory(folders.Logs);
        File.WriteAllText(Path.Combine(folders.Logs, LogFile.RotatedName(1)), "older lines\n");
        File.WriteAllText(Path.Combine(folders.Logs, "notes.txt"), "not a log of Spar's\n");
        File.WriteAllText(Path.Combine(folders.DataRoot, LoggingFile.FileName), """{"level":"Debug"}""");
        File.WriteAllText(Path.Combine(folders.DataRoot, "windows.json"), "{}");
        Directory.CreateDirectory(folders.Data);
        File.WriteAllText(Path.Combine(folders.Data, "settings.json"), """{"secret":"never"}""");
        Directory.CreateDirectory(folders.Profile);
        File.WriteAllText(Path.Combine(folders.Profile, "Cookies"), "never");
        var health = new AppHealth(folders, "com.example.notebook", typeof(DiagnosticsZipTests).Assembly) { EngineVersion = "WebKitGTK 2.52.6" };
        health.Begin("run1");
        _ = health.Record(new InvalidOperationException("boom"), "run1");

        // The log is open for appending while it is packed, as the app's own is.
        var log = LogFile.Open(folders.Logs, LogRotation.Default);
        log.Write(LogLevel.Information, "App", "current line");
        await WaitForAsync(() => File.Exists(Path.Combine(folders.Logs, LogFile.FileName)) && new FileInfo(Path.Combine(folders.Logs, LogFile.FileName)).Length > 0);

        using var buffer = new MemoryStream();
        await health.WriteZipAsync(buffer, Token);
        log.Close();

        buffer.Position = 0;
        using var archive = new ZipArchive(buffer, ZipArchiveMode.Read);
        var names = archive.Entries.Select(entry => entry.FullName).ToArray();
        Assert.Contains("logs/app.log", names);
        Assert.Contains("logs/app.1.log", names);
        Assert.Contains("crashes/run.json", names);
        Assert.Single(names, name => name.StartsWith("crashes/crash-", StringComparison.Ordinal));
        Assert.Contains("logging.json", names);
        Assert.Contains("about.json", names);
        Assert.Equal(6, names.Length);
        Assert.Contains("current line", Read(archive, "logs/app.log"), StringComparison.Ordinal);

        using var about = JsonDocument.Parse(Read(archive, "about.json"));
        var root = about.RootElement;
        Assert.Equal("com.example.notebook", root.GetProperty("appId").GetString());
        Assert.Equal("WebKitGTK 2.52.6", root.GetProperty("engine").GetString());
        Assert.Equal(health.SparVersion, root.GetProperty("sparVersion").GetString());
        Assert.True(root.GetProperty("folderBytes").GetProperty("profile").GetInt64() > 0);
        Assert.True(root.GetProperty("folderBytes").GetProperty("data").GetInt64() > 0);
    }

    [Fact]
    public async Task CollectAsync_writes_into_a_writable_folder_grant_and_refuses_a_read_only_one()
    {
        var folders = SparFolders.ForTest(_root);
        var health = new AppHealth(folders, "com.example.notebook", null);
        var destination = Path.Combine(_root, "out");
        Directory.CreateDirectory(destination);
        var table = new GrantTable(TimeProvider.System);
        var writable = table.AddFolder(destination, FolderAccess.ReadWrite, null)!;
        var readOnly = table.AddFolder(destination, FolderAccess.Read, null)!;

        var saved = await health.CollectAsync(writable, "diagnostics.zip", Token);
        var refused = await health.CollectAsync(readOnly, "other.zip", Token);

        Assert.True(saved.TryGetValue(out var grant));
        Assert.Equal("diagnostics.zip", grant.Name);
        Assert.True(grant.CanWrite);
        using (var archive = ZipFile.OpenRead(Path.Combine(destination, "diagnostics.zip")))
        {
            Assert.Contains("about.json", archive.Entries.Select(entry => entry.FullName));
        }

        Assert.False(refused.IsSuccess);
        Assert.IsType<FileAccessError.ReadOnlyGrant>(refused.Error);
        Assert.False(File.Exists(Path.Combine(destination, "other.zip")));
    }

    [Fact]
    public async Task The_page_command_needs_a_users_action_then_saves_where_the_user_chose()
    {
        using var folder = new TestFolder();
        var target = Path.Combine(folder.Path, "chosen.zip");
        var dialogs = new QueuedDialogs().Choose(target);
        await using var bridge = await TestBridge.OpenAsync(window: new HostWindow(TimeProvider.System, dialogs));

        bridge.Session.Receive(TestBridge.Call(1, "spar", "collectDiagnostics", """{"activation":false}"""));
        var refused = await bridge.Sent.NextAsync().WaitAsync(TimeSpan.FromSeconds(10), Token);
        bridge.Session.Receive(TestBridge.Call(2, "spar", "collectDiagnostics", """{"activation":true,"title":"Save diagnostics"}"""));
        var saved = await bridge.Sent.NextAsync().WaitAsync(TimeSpan.FromSeconds(30), Token);

        Assert.False(refused.Ok);
        using (var error = JsonDocument.Parse(refused.Payload))
        {
            Assert.Equal("notAllowed", error.RootElement.GetProperty("code").GetString());
        }

        Assert.True(saved.Ok, Encoding.UTF8.GetString(saved.Payload.Span));
        using (var grant = JsonDocument.Parse(saved.Payload))
        {
            Assert.Equal("chosen.zip", grant.RootElement.GetProperty("name").GetString());
            Assert.DoesNotContain(folder.Path, Encoding.UTF8.GetString(saved.Payload.Span), StringComparison.OrdinalIgnoreCase);
        }

        var asked = Assert.Single(dialogs.Asked);
        Assert.Equal((FileDialogKind.Save, "Save diagnostics"), (asked.Kind, asked.Title));
        Assert.Equal(new FileFilter("Zip archive", "*.zip"), Assert.Single(asked.Filters));
        using var archive = ZipFile.OpenRead(target);
        Assert.Contains("about.json", archive.Entries.Select(entry => entry.FullName));
    }

    [Fact]
    public void The_suggested_name_is_the_app_id_and_the_UTC_date()
    {
        var late = new DateTimeOffset(2026, 11, 30, 23, 30, 0, TimeSpan.FromHours(-5));

        Assert.Equal("com.example.notebook-diagnostics-2026-12-01.zip", FileCommands.SuggestedName("com.example.notebook", late));
        Assert.Equal("app-diagnostics-2026-12-01.zip", FileCommands.SuggestedName("", late));
    }

    private static string Read(ZipArchive archive, string name) => Encoding.UTF8.GetString(ReadBytes(archive, name));

    private static byte[] ReadBytes(ZipArchive archive, string name)
    {
        using var stream = archive.GetEntry(name)!.Open();
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    private static uint Crc(byte[] bytes)
    {
        var crc = new Crc32();
        crc.Append(bytes);
        return crc.Value;
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "The log line never reached the disk.");
            await Task.Delay(10, Token);
        }
    }
}
