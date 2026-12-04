// The MSIX relaunch spike's probe (spikes/msix-relaunch/RESULTS.md), run in Windows Sandbox's user session with the
// Notebook's MSIX installed: a first instance started one way, then a second started another way while it runs. Each
// line of output is one launch: how, CreateProcess's result, the process's package identity and job membership, its
// exit code, and whether the first instance's log recorded a relaunch.
//   Probe.exe <package family> <installed Notebook.exe> <output file>
using System.Diagnostics;
using System.Text;
using Probe;

var family = args[0];
var executable = args[1];
var output = args[2];
var log = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "com.example.Notebook", "logs", "app.log");
var report = new StringBuilder();

void Note(string line)
{
    var text = $"{DateTime.UtcNow:HH:mm:ss.fff} {line}";
    Console.WriteLine(text);
    report.AppendLine(text);
    File.WriteAllText(output, report.ToString());
}

Note($"probe: in a job {Launcher.InJob(Native.GetCurrentProcess())}, package {Launcher.Family(Native.GetCurrentProcess())}");
Note($"executable {executable}");

LaunchMode[] firsts = [LaunchMode.Shell, LaunchMode.Plain, LaunchMode.Fixture];
LaunchMode[] seconds =
[
    LaunchMode.Plain, LaunchMode.Job, LaunchMode.JobWithoutLimits, LaunchMode.JobBreakawayOk, LaunchMode.Handles,
    LaunchMode.Environment, LaunchMode.HandlesAndEnvironment, LaunchMode.Fixture, LaunchMode.AssignAfter, LaunchMode.Shell,
];

// Each way alone first: the controls.
foreach (var mode in new[] { LaunchMode.Plain, LaunchMode.Job, LaunchMode.Fixture, LaunchMode.AssignAfter })
{
    await Scenario(null, mode);
}

foreach (var first in firsts)
{
    foreach (var second in seconds)
    {
        await Scenario(first, second);
    }
}

Note("done");
File.WriteAllText(output + ".done", "done");

async Task Scenario(LaunchMode? first, LaunchMode second)
{
    KillAll();
    var name = first is null ? $"alone {second}" : $"{first} then {second}";
    Launch? running = null;
    try
    {
        if (first is { } mode)
        {
            var before = Count(" ui-ready at ");
            running = Launcher.Start(mode, executable, family, []);
            if (!running.Started)
            {
                Note($"{name}: FIRST failed {running.Describe()}");
                return;
            }

            var ready = await WaitFor(() => Count(" ui-ready at ") > before, TimeSpan.FromSeconds(30));
            Note($"{name}: first {running.Describe()} ready {ready} notebooks {Notebooks()}");
            if (!ready)
            {
                return;
            }
        }

        var readyBefore = Count(" ui-ready at ");
        var relaunchesBefore = Count("relaunch with ");
        var clock = Stopwatch.StartNew();
        using var launch = Launcher.Start(second, executable, family, ["--from-probe"]);
        if (!launch.Started)
        {
            Note($"{name}: second FAILED {launch.Describe()}");
            return;
        }

        int? exit = first is null ? null : await launch.WaitForExit(TimeSpan.FromSeconds(20));
        if (first is null)
        {
            await WaitFor(() => Count(" ui-ready at ") > readyBefore, TimeSpan.FromSeconds(30));
        }
        else
        {
            await WaitFor(() => Count("relaunch with ") > relaunchesBefore, TimeSpan.FromSeconds(10));
        }

        var relaunches = Count("relaunch with ") - relaunchesBefore;
        var readies = Count(" ui-ready at ") - readyBefore;
        Note($"{name}: second {launch.Describe()} exit {exit?.ToString() ?? "-"} after {clock.ElapsedMilliseconds} ms; relaunch lines +{relaunches}, ui-ready +{readies}, notebooks {Notebooks()}{LastRelaunch(relaunches)}");
    }
    finally
    {
        running?.Dispose();
        KillAll();
    }
}

string LastRelaunch(int added) =>
    added == 0 ? "" : "; " + ReadLog().Split('\n').Last(line => line.Contains("relaunch with ", StringComparison.Ordinal)).Trim();

int Count(string text) => ReadLog().Split('\n').Count(line => line.Contains(text, StringComparison.Ordinal));

string ReadLog()
{
    try
    {
        using var stream = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return new StreamReader(stream).ReadToEnd();
    }
    catch (IOException)
    {
        return "";
    }
}

static int Notebooks() => Process.GetProcessesByName("Notebook").Length;

static void KillAll()
{
    foreach (var process in Process.GetProcessesByName("Notebook"))
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
        }
    }

    var deadline = DateTime.UtcNow.AddSeconds(10);
    while (Notebooks() > 0 && DateTime.UtcNow < deadline)
    {
        Thread.Sleep(100);
    }

    Thread.Sleep(500);
}

static async Task<bool> WaitFor(Func<bool> condition, TimeSpan limit)
{
    var deadline = DateTime.UtcNow + limit;
    while (!condition())
    {
        if (DateTime.UtcNow >= deadline)
        {
            return false;
        }

        await Task.Delay(100);
    }

    return true;
}
