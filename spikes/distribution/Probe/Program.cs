// DistProbe, the app the distribution spike installs in every format (RESULTS.md). Each start appends one JSON line to
// launches.jsonl: its arguments, version, path and package identity, so a deep link, a file association and an update
// show up as launches. "register" and "unregister" write and remove the per-user registration Spar would write for a
// single executable; "wait N" keeps the process running N seconds, for updates of a running app.
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using DistProbe;

var version = typeof(Registration).Assembly.GetName().Version?.ToString(3) ?? "?";
var exe = Environment.ProcessPath ?? "";
Log(new()
{
    ["event"] = "start",
    ["args"] = string.Join(" | ", args),
    ["version"] = version,
    ["exe"] = exe,
    ["package"] = Identity.PackageFullName() ?? "",
    ["aumid"] = Identity.ProcessAumid() ?? "",
});

switch (args)
{
    case ["register", var aumid]:
        var clock = Stopwatch.StartNew();
        var written = Registration.Register(exe, aumid, version);
        Log(new() { ["event"] = "registered", ["ms"] = clock.Elapsed.TotalMilliseconds.ToString("0.0"), ["written"] = written });
        return 0;
    case ["unregister", var aumid]:
        var removed = Registration.Unregister(aumid);
        Log(new() { ["event"] = "unregistered", ["removed"] = removed });
        return 0;
    case ["shortcut", var path, var aumid]:
        // The shortcut alone, at a path of the caller's: for checking the COM calls outside the Start menu.
        Shortcut.Create(path, exe, aumid);
        Log(new() { ["event"] = "shortcut", ["path"] = path });
        return 0;
    case ["wait", var seconds]:
        Thread.Sleep(TimeSpan.FromSeconds(int.Parse(seconds, System.Globalization.CultureInfo.InvariantCulture)));
        Log(new() { ["event"] = "waited", ["version"] = version });
        return 0;
    default:
        return 0;
}

static void Log(Dictionary<string, string> fields)
{
    // In the guest, C:\spar\out; on the host only a folder the caller names, never the developer's own profile.
    var folder = Environment.GetEnvironmentVariable("DISTPROBE_LOG")
        ?? (Directory.Exists(@"C:\spar\out") ? @"C:\spar\out" : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DistProbe"));
    Directory.CreateDirectory(folder);

    using var buffer = new MemoryStream();
    using (var writer = new Utf8JsonWriter(buffer))
    {
        writer.WriteStartObject();
        writer.WriteString("time", DateTimeOffset.Now.ToString("HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture));
        writer.WriteNumber("pid", Environment.ProcessId);
        foreach (var (name, value) in fields)
        {
            writer.WriteString(name, value);
        }

        writer.WriteEndObject();
    }

    var line = Encoding.UTF8.GetString(buffer.ToArray()) + "\n";
    for (var attempt = 0; attempt < 20; attempt++)
    {
        try
        {
            File.AppendAllText(Path.Combine(folder, "launches.jsonl"), line);
            return;
        }
        catch (IOException)
        {
            Thread.Sleep(50);
        }
    }
}
