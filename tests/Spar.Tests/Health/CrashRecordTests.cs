using System.Text.Json;
using Spar.Health;
using Spar.Hosting;
using Spar.Logging;

namespace Spar.Tests.Health;

/// <summary>
/// Crash records and the run mark (decisions "M3f's decide-first questions", item 9, and "M3f: the system-services
/// spike's proposals", items 1 and 2): an unhandled exception's record, with its inner exceptions and thread; a run
/// that left a mark it never ended becomes a record with no exception; <c>LastCrash</c> is the newest record since the
/// previous start; the 10 newest are kept.
/// </summary>
public sealed class CrashRecordTests : IDisposable
{
    private readonly string _root = Path.Combine(TestFolders.Artifacts(), "test-host", "crash-records", Guid.NewGuid().ToString("N")[..12]);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void A_first_start_has_no_crash_and_leaves_a_mark_that_has_not_ended()
    {
        var health = Health();

        health.Begin("run1");

        Assert.Null(health.LastCrash);
        var mark = health.Records.ReadMark();
        Assert.NotNull(mark);
        Assert.Equal(("run1", false), (mark.RunId, mark.Ended));
    }

    [Fact]
    public void A_run_that_never_ended_is_recorded_as_ended_unexpectedly_by_the_next_start()
    {
        var first = Health();
        first.Begin("run1");

        var second = Health();
        second.Begin("run2");

        var crash = Assert.IsType<CrashRecord>(second.LastCrash);
        Assert.True(crash.EndedUnexpectedly);
        Assert.Equal(CrashRecords.UnexpectedEnd, crash.Exception);
        Assert.Null(crash.Details);
        var (_, runId) = Assert.Single(second.Records.Read());
        Assert.Equal("run1", runId);

        // A third start after a clean end of the second reports nothing.
        second.End();
        var third = Health();
        third.Begin("run3");
        Assert.Null(third.LastCrash);
    }

    [Fact]
    public void A_run_that_recorded_its_exception_is_not_recorded_again()
    {
        var first = Health();
        first.Begin("run1");
        var path = first.Record(new InvalidOperationException("outer", new IOException("inner cause")), "run1");

        var second = Health();
        second.Begin("run2");

        Assert.NotNull(path);
        var crash = Assert.IsType<CrashRecord>(second.LastCrash);
        Assert.False(crash.EndedUnexpectedly);
        Assert.Equal("System.InvalidOperationException: outer", crash.Exception);
        Assert.Contains("inner cause", crash.Details, StringComparison.Ordinal);
        Assert.Contains("System.IO.IOException", crash.Details, StringComparison.Ordinal);
        Assert.Single(second.Records.Read());
    }

    [Fact]
    public void A_record_names_the_thread_and_the_versions()
    {
        var health = Health();
        health.EngineVersion = "WebView2 Runtime 142.0.1";
        CrashRecord? record = null;
        var thread = new Thread(() => record = health.FromException(new TimeoutException("late"), DateTimeOffset.UtcNow, Thread.CurrentThread))
        {
            Name = "Copy worker",
        };
        thread.Start();
        thread.Join();

        Assert.NotNull(record);
        Assert.StartsWith("Copy worker (", record.Thread, StringComparison.Ordinal);
        Assert.Equal("WebView2 Runtime 142.0.1", record.EngineVersion);
        Assert.Equal(health.SparVersion, record.SparVersion);
        Assert.NotEmpty(record.SparVersion);
        Assert.NotEmpty(record.OsVersion);
    }

    [Fact]
    public void Only_the_ten_newest_records_are_kept()
    {
        var health = Health();
        var start = new DateTimeOffset(2026, 11, 30, 8, 0, 0, TimeSpan.Zero);
        for (var index = 0; index < 13; index++)
        {
            _ = health.Records.Write(new CrashRecord(start.AddMinutes(index), $"crash {index}", "1.0", "os"), $"r{index}");
        }

        health.Begin("now");

        var kept = health.Records.Read();
        Assert.Equal(CrashRecords.Kept, kept.Count);
        Assert.Equal("crash 12", kept[0].Record.Exception);
        Assert.Equal("crash 3", kept[^1].Record.Exception);
    }

    [Fact]
    public void A_test_run_reports_the_newest_record_in_its_own_folder_and_writes_no_mark()
    {
        var seeded = Health();
        _ = seeded.Records.Write(new CrashRecord(DateTimeOffset.UtcNow, "System.Exception: seeded", "1.0", "os"), "seed");

        var health = Health();
        health.Load();

        Assert.Equal("System.Exception: seeded", health.LastCrash?.Exception);
        Assert.Null(health.Records.ReadMark());
    }

    [Fact]
    public void The_crash_handler_writes_the_record_then_the_log_line()
    {
        var health = Health();
        var log = new HostLog(standardError: false);
        log.UseFile(health.Folders.Logs, LogLevels.BuildDefault(development: false), LogRotation.Default);

        CrashHandler.OnUnhandled(health, log, new InvalidOperationException("the copy failed"));

        var (record, runId) = Assert.Single(health.Records.Read());
        Assert.Equal(log.RunId, runId);
        Assert.Equal("System.InvalidOperationException: the copy failed", record.Exception);
        var text = File.ReadAllText(Path.Combine(health.Folders.Logs, LogFile.FileName));
        Assert.Contains("Unhandled exception; the app ends (crash record ", text, StringComparison.Ordinal);
        Assert.Contains("the copy failed", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_record_is_JSON_with_the_fields_support_reads()
    {
        var health = Health();
        var path = health.Record(new InvalidOperationException("boom"), "run9");

        using var json = JsonDocument.Parse(File.ReadAllBytes(path!));
        var root = json.RootElement;
        Assert.Equal("run9", root.GetProperty("runId").GetString());
        Assert.Equal("exception", root.GetProperty("kind").GetString());
        Assert.Equal("System.InvalidOperationException: boom", root.GetProperty("exception").GetString());
        Assert.StartsWith(CrashRecords.RecordPrefix, Path.GetFileName(path), StringComparison.Ordinal);
        Assert.Equal(Path.Combine(_root, "crashes"), Path.GetDirectoryName(path));
    }

    [Fact]
    public void The_crashes_folder_defaults_under_the_data_root_and_spar_Folders_moves_it()
    {
        var moved = Path.Combine(_root, "elsewhere");

        Assert.Equal(Path.Combine(_root, "crashes"), SparFolders.ForTest(_root).Crashes);
        Assert.Equal(Path.Combine(_root, "crashes"), SparFolders.Under(_root, new FolderOptions()).Crashes);
        Assert.Equal(moved, SparFolders.Under(_root, new FolderOptions().Crashes(moved)).Crashes);
    }

    private AppHealth Health() => new(SparFolders.ForTest(_root), "com.example.tests", typeof(CrashRecordTests).Assembly);
}
