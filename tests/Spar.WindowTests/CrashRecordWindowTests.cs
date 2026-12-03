using System.Text.Json;
using Spar.Testing;

namespace Spar.WindowTests;

/// <summary>
/// Crash records on the real hosts (decisions "M3f's decide-first questions", items 9 and 11, and "M3f: the
/// system-services spike's proposals", items 1 and 2), on WindowHost's Production executable: an unhandled exception on
/// a thread of its own leaves a crash record and its log line; <c>Environment.FailFast</c> leaves nothing, and the next
/// start records the run as ended unexpectedly; a clean exit marks the run ended. On Windows it runs only in Windows
/// Sandbox's user-session lane: each crash there leaves a Windows Error Reporting report, which the developer's machine
/// must not collect. On Linux it runs with the other black-box tests (the runners keep core dumps off).
/// </summary>
[Trait("Surface", "BlackBox")]
public sealed class CrashRecordWindowTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Explicit = true)]
    [Trait(SandboxLane.Trait, "UserSession")]
    [Trait("OS", "Windows")]
    public async Task A_crash_and_a_fail_fast_leave_records_the_next_start_reads_in_the_Sandbox()
    {
        SandboxLane.SkipUnlessUserSession();
        await CrashTwiceThenStartAsync();
    }

    [Fact]
    [Trait("OS", "Linux")]
    public async Task A_crash_and_a_fail_fast_leave_records_the_next_start_reads_on_Linux()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "On Windows a crash leaves a Windows Error Reporting report: the Sandbox variant runs it there.");
        WindowSupport.SkipUnlessBlackBox();
        await CrashTwiceThenStartAsync();
    }

    private static async Task CrashTwiceThenStartAsync()
    {
        // The first run throws on a thread of its own: a record, its log line, and a mark that never ended.
        var first = await SparBlackBox.LaunchAsync(Projects.WindowHost, o =>
        {
            o.Arguments.Add("--crash-on-request");
            o.KeepData = true;
        }, Token);
        var root = first.DataRoot;
        var crashes = Path.Combine(first.AppFolder, "crashes");
        var logs = first.LogsFolder;
        try
        {
            File.WriteAllText(Path.Combine(first.AppFolder, "crash-request"), "exception");
            var firstExit = await first.WaitForExitAsync(Token);
            await first.DisposeAsync();

            Assert.NotEqual(0, firstExit);
            var record = Assert.Single(Directory.GetFiles(crashes, "crash-*.json"));
            using (var json = JsonDocument.Parse(File.ReadAllBytes(record)))
            {
                Assert.Equal("System.InvalidOperationException: WindowHost crashed on request.", json.RootElement.GetProperty("exception").GetString());
                Assert.StartsWith("Crash on request", json.RootElement.GetProperty("thread").GetString(), StringComparison.Ordinal);
                Assert.Contains("CrashOnRequest", json.RootElement.GetProperty("details").GetString(), StringComparison.Ordinal);
            }

            Assert.Contains("Unhandled exception; the app ends (crash record ", ReadLogs(logs), StringComparison.Ordinal);

            // The second run fails fast: nothing in process, and its mark stays unended.
            await using (var second = await SparBlackBox.LaunchAsync(Projects.WindowHost, o =>
            {
                o.Arguments.Add("--crash-on-request");
                o.DataRoot = root;
                o.KeepData = true;
            }, Token))
            {
                File.WriteAllText(Path.Combine(second.AppFolder, "crash-request"), "failfast");
                Assert.NotEqual(0, await second.WaitForExitAsync(Token));
            }

            Assert.Single(Directory.GetFiles(crashes, "crash-*.json"));

            // The third start records the second's unexpected end, and its clean exit marks its own run ended.
            await using (var third = await SparBlackBox.LaunchAsync(Projects.WindowHost, o =>
            {
                o.DataRoot = root;
                o.KeepData = true;
            }, Token))
            {
                var records = Directory.GetFiles(crashes, "crash-*.json").Select(File.ReadAllText).ToArray();
                Assert.Equal(2, records.Length);
                Assert.Contains(records, text => text.Contains("\"kind\": \"endedUnexpectedly\"", StringComparison.Ordinal));
                Assert.False(Mark(crashes).GetProperty("ended").GetBoolean());
                await third.CloseAsync(Token);
            }

            Assert.True(Mark(crashes).GetProperty("ended").GetBoolean());
            Results.Append("crash-records.txt", $"first exit {firstExit}; records {Directory.GetFiles(crashes, "crash-*.json").Length}");
        }
        finally
        {
            await TestDataRoots.DeleteAsync(root, TimeSpan.FromSeconds(10));
        }
    }

    private static JsonElement Mark(string crashes) =>
        JsonDocument.Parse(File.ReadAllBytes(Path.Combine(crashes, "run.json"))).RootElement.Clone();

    private static string ReadLogs(string logs)
    {
        using var stream = new FileStream(Path.Combine(logs, "app.log"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
