using Microsoft.Extensions.Logging;
using Spar.Logging;

namespace Spar.Tests.Health;

/// <summary>
/// The log file's rotation during the run (decision "M3f's decide-first questions", item 8): only a file allowed to
/// rotate does, before a batch once the file has passed the size; the files move up and the oldest goes; another
/// process's file, which never rotates, keeps its lines in the file it opened.
/// </summary>
public sealed class LogRotationTests : IDisposable
{
    private readonly string _root = Path.Combine(TestFolders.Artifacts(), "test-host", "log-rotation", Guid.NewGuid().ToString("N")[..12]);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task A_file_not_allowed_to_rotate_grows_past_the_size()
    {
        var file = LogFile.Open(_root, new LogRotation(3, 1_000));

        for (var round = 0; round < 4; round++)
        {
            await WriteAndWaitAsync(file, round);
        }

        file.Close();
        Assert.Equal([LogFile.FileName], Names());
        Assert.True(new FileInfo(file.Path).Length > 3_000);
    }

    [Fact]
    public async Task An_allowed_file_rotates_during_the_run_and_keeps_only_its_count()
    {
        var file = LogFile.Open(_root, new LogRotation(3, 1_000)).AllowRotation();

        for (var round = 0; round < 6; round++)
        {
            await WriteAndWaitAsync(file, round);
        }

        file.Close();
        Assert.Equal([LogFile.RotatedName(1), LogFile.RotatedName(2), LogFile.FileName], Names());

        // The newest lines are in app.log, the ones before in app.1.log, then app.2.log; the oldest rounds are gone.
        Assert.Contains("round 5", ReadShared(file.Path), StringComparison.Ordinal);
        Assert.Contains("round 4", ReadShared(Path.Combine(_root, LogFile.RotatedName(1))), StringComparison.Ordinal);
        Assert.Contains("round 3", ReadShared(Path.Combine(_root, LogFile.RotatedName(2))), StringComparison.Ordinal);
        var all = string.Concat(Names().Select(name => ReadShared(Path.Combine(_root, name))));
        Assert.DoesNotContain("round 0", all, StringComparison.Ordinal);
    }

    [Fact]
    public void A_file_over_the_size_at_start_rotates_with_the_first_batch_once_allowed()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, LogFile.FileName), new string('x', 2_000));

        var file = LogFile.Open(_root, new LogRotation(5, 1_000)).AllowRotation();
        file.Write(LogLevel.Information, "App", "fresh");
        file.Close();

        Assert.Equal(2_000, new FileInfo(Path.Combine(_root, LogFile.RotatedName(1))).Length);
        Assert.EndsWith("App  fresh", Assert.Single(ReadShared(file.Path).Split(LogLine.NewLine, StringSplitOptions.RemoveEmptyEntries)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Another_processs_lines_stay_in_the_file_it_opened_when_the_holder_rotates()
    {
        var other = LogFile.Open(_root, new LogRotation(3, 1_000));
        await WriteAndWaitAsync(other, 0);
        var holder = LogFile.Open(_root, new LogRotation(3, 1_000)).AllowRotation();

        await WriteAndWaitAsync(holder, 1);
        await WriteAndWaitAsync(holder, 2);
        other.Write(LogLevel.Information, "Other", "after the rotation");
        other.Close();
        holder.Close();

        var all = string.Concat(Names().Select(name => ReadShared(Path.Combine(_root, name))));
        Assert.Contains("after the rotation", all, StringComparison.Ordinal);
        Assert.Contains(LogFile.RotatedName(1), Names());
    }

    [Fact]
    public void Rotation_takes_two_to_a_hundred_files_and_one_to_1024_megabytes()
    {
        var options = new LoggingOptions();

        Assert.Equal(new LogRotation(5, 10L * 1024 * 1024), options.FileRotation);
        Assert.Equal(new LogRotation(2, 1024L * 1024), options.Rotation(files: 2, megabytes: 1).FileRotation);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.Rotation(files: 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => options.Rotation(files: 101));
        Assert.Throws<ArgumentOutOfRangeException>(() => options.Rotation(megabytes: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => options.Rotation(megabytes: 1025));
    }

    /// <summary>One batch of about 1.2 KB, written before the next starts, so each round is a batch of its own.</summary>
    private async Task WriteAndWaitAsync(LogFile file, int round)
    {
        file.Write(LogLevel.Information, "App", $"round {round} " + new string('.', 1_200));
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            // The writer rotates only before a batch, so the round's line is in app.log once it is on the disk.
            if (ReadShared(Path.Combine(_root, LogFile.FileName)).Contains($"round {round} ", StringComparison.Ordinal))
            {
                return;
            }

            await Task.Delay(10, Token);
        }

        Assert.Fail($"Round {round} never reached the disk.");
    }

    /// <summary>Reads a log another handle may still be appending to.</summary>
    private static string ReadShared(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Not written yet, or rotated away between the listing and the read.
            return "";
        }
    }

    private string[] Names()
    {
        if (!Directory.Exists(_root))
        {
            return [];
        }

        var names = Directory.GetFiles(_root).Select(path => Path.GetFileName(path)!).ToArray();
        Array.Sort(names, StringComparer.Ordinal);
        return names;
    }
}
